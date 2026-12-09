using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Push "Cambio de estado de mi reporte" (plan §6 Etapa 8 table; T29): notifies the reporting account when its report
/// becomes Validado, Rechazado, Fusionado, Derivado or Resuelto (including resolution by a crew execution), through the
/// existing <see cref="NotificacionService"/> / <see cref="NotificacionObservador"/> path.
/// </summary>
public sealed class NotificacionEstadoReporteTests
{
    private const int Bache = 6;
    private static readonly (double Lat, double Lon) Punto = (-17.7801, -63.179);

    [Fact]
    public async Task Lifecycle_validated_derived_and_resolved_pushes_each_state_to_the_reporter_and_records_each_send()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        await host.RegistrarDispositivoOk(reporta, "token-reporta");
        var entidad = await NotificacionesHost.Data(await host.Host.Send(HttpMethod.Post, "/api/admin/entidades", admin, new { nombre = "CRE" }));
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto, descripcion: "Pozo en esquina");
        await host.EsperarProcesados(1); // ReportePendiente
        Assert.Empty(host.Sender.Envios);

        // 1. Validado -> queues IncidenteCerca + ReporteValidado
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "validar")).StatusCode);
        await host.EsperarProcesados(3);

        // 2. Derivado -> queues IncidenteCerca + ReporteDerivado
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "derivar", new { idEntidad = entidad.GetProperty("idEntidad").GetInt32() })).StatusCode);
        await host.EsperarProcesados(5);

        // 3. Resuelto -> queues ReporteResuelto
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "resolver")).StatusCode);
        await host.EsperarProcesados(6);

        var envios = host.Sender.Envios.Where(e => e.Mensaje.Datos.GetValueOrDefault("tipo") == TiposNotificacion.CambioEstadoReporte).ToList();
        Assert.Equal(3, envios.Count);
        Assert.All(envios, e =>
        {
            Assert.Equal(["token-reporta"], e.Tokens);
            Assert.Equal(NotificacionService.TituloCambioEstadoReporte, e.Mensaje.Titulo);
            Assert.Equal(id.ToString(), e.Mensaje.Datos["idIncidente"]);
            // No coordinates, description, tracking code or account in the payload.
            Assert.Equal(new[] { "estado", "idIncidente", "tipo" }, e.Mensaje.Datos.Keys.Order().ToArray());
        });
        Assert.Equal([EstadosIncidente.Validado, EstadosIncidente.Derivado, EstadosIncidente.Resuelto], envios.Select(e => e.Mensaje.Datos["estado"]));
        Assert.Contains("validado", envios[0].Mensaje.Cuerpo, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("derivado", envios[1].Mensaje.Cuerpo, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("resuelto", envios[2].Mensaje.Cuerpo, StringComparison.OrdinalIgnoreCase);

        var enviadas = host.Datos.EnviadasSnapshot().Where(e => e.IdCuenta == idReporta && e.IdIncidente == id).ToList();
        Assert.Equal(
            [TiposNotificacion.ReporteValidado, TiposNotificacion.ReporteDerivado, TiposNotificacion.ReporteResuelto],
            enviadas.Select(e => e.Tipo));
        Assert.All(enviadas, e => Assert.Equal(ResultadosNotificacion.Enviado, e.Resultado));
    }

    [Fact]
    public async Task Rejected_and_merged_reports_push_to_their_own_reporter_only()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (reportaRechazado, idRechazado) = await host.Incidentes.Ciudadano();
        var (reportaFusionado, idFusionado) = await host.Incidentes.Ciudadano();
        var (reportaDestino, idDestino) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        await host.RegistrarDispositivoOk(reportaRechazado, "token-rechazado");
        await host.RegistrarDispositivoOk(reportaFusionado, "token-fusionado");
        await host.RegistrarDispositivoOk(reportaDestino, "token-destino");

        var incRechazado = await host.Incidentes.ReportarOk(reportaRechazado, Bache, Punto);
        var incDestino = await host.Incidentes.ReportarOk(reportaDestino, Bache, Punto);
        var incFusionado = await host.Incidentes.ReportarOk(reportaFusionado, Bache, Punto);
        await host.EsperarProcesados(3);

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, incRechazado, "rechazar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, incFusionado, "fusionar", new { idIncidenteDestino = incDestino })).StatusCode);
        await host.EsperarProcesados(5);

        var envios = host.Sender.Envios.Where(e => e.Mensaje.Datos.GetValueOrDefault("tipo") == TiposNotificacion.CambioEstadoReporte).ToList();
        Assert.Equal(2, envios.Count);
        var rechazo = Assert.Single(envios, e => e.Mensaje.Datos["estado"] == EstadosIncidente.Rechazado);
        Assert.Equal(["token-rechazado"], rechazo.Tokens);
        Assert.Equal(incRechazado.ToString(), rechazo.Mensaje.Datos["idIncidente"]);

        var fusion = Assert.Single(envios, e => e.Mensaje.Datos["estado"] == EstadosIncidente.Fusionado);
        Assert.Equal(["token-fusionado"], fusion.Tokens);
        Assert.Equal(incFusionado.ToString(), fusion.Mensaje.Datos["idIncidente"]);

        // The target report's author is NOT notified by the merge (its state did not change).
        Assert.DoesNotContain(host.Sender.Envios, e => e.Tokens.Contains("token-destino"));
        Assert.DoesNotContain(host.Datos.EnviadasSnapshot(), e => e.IdCuenta == idDestino);
        Assert.Contains(host.Datos.EnviadasSnapshot(), e => e.Tipo == TiposNotificacion.ReporteRechazado && e.IdCuenta == idRechazado && e.IdIncidente == incRechazado && e.Resultado == ResultadosNotificacion.Enviado);
        Assert.Contains(host.Datos.EnviadasSnapshot(), e => e.Tipo == TiposNotificacion.ReporteFusionado && e.IdCuenta == idFusionado && e.IdIncidente == incFusionado && e.Resultado == ResultadosNotificacion.Enviado);
    }

    [Fact]
    public async Task Crew_execution_Resuelto_pushes_to_the_reporter_and_non_resolving_or_replayed_executions_do_not()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (cuadrilla, idCuadrilla) = await host.Cuadrilla();
        await host.Notificaciones.RegistrarDispositivoOk(reporta, "token-reporta");

        var incidente = await host.Incidentes.ReportarOk(reporta, CuadrillasHost.SumideroTapado, IncidentesHost.SobreTramo60);
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, incidente, "validar")).StatusCode);
        var orden = await host.CrearOk(incidente, idCuadrilla);
        // Drain ReportePendiente + IncidenteCerca + ReporteValidado + OrdenAsignada
        await host.Notificaciones.EsperarProcesados(4);

        // Non-resolving execution (Observado) must NOT push a state change to the reporter.
        var antes = host.Notificaciones.Cola.Procesados;
        Assert.Equal(HttpStatusCode.Created, (await host.Ejecutar(cuadrilla, orden, "clave-obs", resultado: "Observado")).StatusCode);
        Assert.Equal(antes, host.Notificaciones.Cola.Procesados);

        // Resuelto execution resolves the incident and pushes ReporteResuelto to the reporter.
        Assert.Equal(HttpStatusCode.Created, (await host.Ejecutar(cuadrilla, orden, "clave-res", resultado: "Resuelto")).StatusCode);
        await host.Notificaciones.EsperarProcesados(antes + 1);

        // Idempotent retry must NOT push again.
        Assert.Equal(HttpStatusCode.OK, (await host.Ejecutar(cuadrilla, orden, "clave-res", resultado: "Resuelto")).StatusCode);

        var resuelto = Assert.Single(host.Notificaciones.Sender.Envios, e =>
            e.Mensaje.Datos.GetValueOrDefault("tipo") == TiposNotificacion.CambioEstadoReporte &&
            e.Mensaje.Datos.GetValueOrDefault("estado") == EstadosIncidente.Resuelto);
        Assert.Equal(["token-reporta"], resuelto.Tokens);
        Assert.Equal(incidente.ToString(), resuelto.Mensaje.Datos["idIncidente"]);
        Assert.Single(host.Notificaciones.Datos.EnviadasSnapshot(), e =>
            e.Tipo == TiposNotificacion.ReporteResuelto && e.IdCuenta == idReporta && e.IdIncidente == incidente && e.Resultado == ResultadosNotificacion.Enviado);
    }

    [Fact]
    public async Task Expired_incident_does_not_push_to_the_reporter()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        await host.RegistrarDispositivoOk(reporta, "token-reporta");
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "validar", new { vigenciaHoras = 1 })).StatusCode);
        await host.EsperarProcesados(3);

        host.Incidentes.Reloj.Now = host.Incidentes.Reloj.Now.AddHours(2);
        var servicio = host.Host.App.Services.GetRequiredService<IncidenteService>();
        Assert.Equal(1, await servicio.ExpirarVencidosAsync());
        // Queue a known job after expiry to flush the FIFO queue.
        var otro = await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        await host.EsperarProcesados(4);

        Assert.DoesNotContain(host.Sender.Envios, e => e.Mensaje.Datos.GetValueOrDefault("estado") == EstadosIncidente.Expirado);
        Assert.Single(host.Datos.EnviadasSnapshot(), e => e.IdCuenta == idReporta && e.IdIncidente == id);
        Assert.NotEqual(Guid.Empty, otro);
    }

    [Fact]
    public async Task Deleted_or_suspended_reporter_or_reporter_without_active_device_gets_no_push_and_no_row()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (eliminada, idEliminada) = await host.Incidentes.Ciudadano();
        var (sinDispositivo, idSinDispositivo) = await host.Incidentes.Ciudadano();
        var (desactivado, idDesactivado) = await host.Incidentes.Ciudadano();
        var (suspendida, idSuspendida) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);

        await host.RegistrarDispositivoOk(eliminada, "token-eliminada");
        var idDisp = await host.RegistrarDispositivoOk(desactivado, "token-desactivado");
        await host.RegistrarDispositivoOk(suspendida, "token-suspendida");

        var incEliminada = await host.Incidentes.ReportarOk(eliminada, Bache, Punto);
        var incSinDisp = await host.Incidentes.ReportarOk(sinDispositivo, Bache, Punto);
        var incDesact = await host.Incidentes.ReportarOk(desactivado, Bache, Punto);
        var incSusp = await host.Incidentes.ReportarOk(suspendida, Bache, Punto);

        // Delete first account (anonymizes IdCuentaReportante and removes its devices).
        Assert.Equal(HttpStatusCode.NoContent, (await host.Host.Send(HttpMethod.Delete, "/api/cuentas/yo", eliminada)).StatusCode);
        // Deactivate device of third account (logout).
        await host.Datos.DesactivarDeCuentaAsync(idDesactivado, idDisp, CancellationToken.None);
        // Suspend fourth account directly in store.
        host.Host.Store.Cuentas[idSuspendida] = host.Host.Store.Cuentas[idSuspendida] with { Estado = EstadosCuenta.Suspendida };

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, incEliminada, "rechazar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, incSinDisp, "rechazar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, incDesact, "rechazar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, incSusp, "rechazar")).StatusCode);
        // 4 ReportePendiente + 3 ReporteRechazado (eliminada has IdCuentaReportante == null so not even queued)
        await host.EsperarProcesados(7);

        Assert.Empty(host.Sender.Envios);
        Assert.Empty(host.Datos.EnviadasSnapshot());
        Assert.DoesNotContain(host.Datos.EnviadasSnapshot(), e => e.IdCuenta == idEliminada || e.IdCuenta == idSinDispositivo || e.IdCuenta == idDesactivado || e.IdCuenta == idSuspendida);
    }

    [Fact]
    public async Task Invalid_token_is_deactivated_and_failing_sender_never_rolls_back_the_transition()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        await host.RegistrarDispositivoOk(reporta, "token-invalido");
        await host.RegistrarDispositivoOk(reporta, "token-ok");
        host.Sender.Resultado = t => t == "token-invalido" ? EstadoEnvioPush.TokenInvalido : EstadoEnvioPush.Enviado;
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "validar")).StatusCode);
        await host.EsperarProcesados(3);

        var dispositivos = host.Datos.DispositivosSnapshot().ToDictionary(d => d.TokenFcm);
        Assert.False(dispositivos["token-invalido"].Activo);
        Assert.True(dispositivos["token-ok"].Activo);
        Assert.Equal(host.Incidentes.Reloj.Now, dispositivos["token-ok"].UltimoUso);
        Assert.Contains(host.Datos.EnviadasSnapshot(), e => e.Tipo == TiposNotificacion.ReporteValidado && e.IdCuenta == idReporta && e.Resultado == ResultadosNotificacion.Enviado);

        // Now sender throws: transition to Resuelto still commits and records Fallido.
        host.Sender.Throw = new HttpRequestException("FCM caído");
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "resolver")).StatusCode);
        await host.EsperarProcesados(4);

        Assert.Equal(EstadosIncidente.Resuelto, host.Incidentes.Incidentes.Get(id)!.Estado);
        Assert.Contains(host.Datos.EnviadasSnapshot(), e => e.Tipo == TiposNotificacion.ReporteResuelto && e.IdCuenta == idReporta && e.Resultado == ResultadosNotificacion.Fallido);
    }

    [Fact]
    public async Task Without_FCM_configuration_the_reporter_send_is_recorded_as_NoConfigurado()
    {
        var handler = new FakeFcm();
        await using var host = await NotificacionesHost.StartAsync(services: s =>
            s.AddSingleton<IPushSender>(new FcmHttpV1Sender(new FcmOptions(), new HttpClient(handler), TimeProvider.System, NullLogger<FcmHttpV1Sender>.Instance)));
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        await host.RegistrarDispositivoOk(reporta, "token-reporta");
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "rechazar")).StatusCode);
        await host.EsperarProcesados(2);

        Assert.Empty(handler.Requests);
        Assert.Contains(host.Datos.EnviadasSnapshot(), e => e.Tipo == TiposNotificacion.ReporteRechazado && e.IdCuenta == idReporta && e.Resultado == ResultadosNotificacion.NoConfigurado);
    }
}
