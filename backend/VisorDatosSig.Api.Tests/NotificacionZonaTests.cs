using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Zone notifications (PT-28, V17) and the push to validators (PT-47, V27), driven through the incident endpoints with
/// the grid H3, a fake <see cref="IH3Vecindad"/> and a fake <see cref="IPushSender"/>.
/// </summary>
public sealed class NotificacionZonaTests
{
    private const int Bache = 6;
    private static readonly (double Lat, double Lon) Punto = (-17.7801, -63.179);
    private static readonly (double Lat, double Lon) MismaCelda = (-17.7802, -63.1791);
    private static readonly (double Lat, double Lon) AnilloUno = (-17.7801, -63.176);   // one grid cell east
    private static readonly (double Lat, double Lon) AnilloDos = (-17.7801, -63.173);   // two grid cells east

    [Fact]
    public async Task A_validated_incident_notifies_the_accounts_with_a_saved_place_in_the_zone_and_nobody_else_V17()
    {
        await using var host = await NotificacionesHost.StartAsync(new Dictionary<string, string?> { ["Notificaciones:AnillosH3"] = "1" });
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (cerca, idCerca) = await host.Incidentes.Ciudadano();
        var (vecina, idVecina) = await host.Incidentes.Ciudadano();
        var (lejos, idLejos) = await host.Incidentes.Ciudadano();
        var (sinAvisos, idSinAvisos) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(cerca, "Casa", MismaCelda);
        await host.GuardarLugarOk(vecina, "Casa", AnilloUno);
        await host.GuardarLugarOk(lejos, "Casa", AnilloDos);
        await host.GuardarLugarOk(sinAvisos, "Casa", MismaCelda, recibirAvisos: false);
        await host.RegistrarDispositivoOk(reporta, "token-reporta");
        await host.RegistrarDispositivoOk(cerca, "token-cerca");
        await host.RegistrarDispositivoOk(vecina, "token-vecina");
        await host.RegistrarDispositivoOk(lejos, "token-lejos");
        await host.RegistrarDispositivoOk(sinAvisos, "token-sin-avisos");
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto, descripcion: "Frente a la casa de Ana");
        await host.EsperarProcesados(1);
        Assert.Empty(host.Sender.Envios); // a pending report notifies no citizen (D25)

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "validar")).StatusCode);
        await host.EsperarProcesados(3); // ReportePendiente + IncidenteCerca + ReporteValidado

        var (tokens, mensaje) = Assert.Single(host.Sender.Envios, e => e.Mensaje.Datos.GetValueOrDefault("tipo") == TiposNotificacion.IncidenteCerca);
        Assert.Equal(["token-cerca", "token-vecina"], tokens.Order());
        Assert.Equal("Aviso cerca de tu lugar guardado", mensaje.Titulo);
        Assert.Equal("Bache confirmado cerca de un lugar que guardaste. Mirá el mapa y, si podés, evitá la zona.", mensaje.Cuerpo);
        // Only what the app needs: no coordinates (they would reveal where the saved place is), description, account or code.
        Assert.Equal(new Dictionary<string, string> { ["tipo"] = "IncidenteCerca", ["idIncidente"] = id.ToString(), ["idTipo"] = "6", ["categoria"] = "TransitoVias" },
            mensaje.Datos.OrderBy(d => d.Key).ToDictionary());
        Assert.Contains(host.Vecindad.Calls, c => c == (GridH3.Celda(Punto.Lat, Punto.Lon), 1));
        var enviadasZona = host.Datos.EnviadasSnapshot().Where(e => e.Tipo == TiposNotificacion.IncidenteCerca).ToList();
        Assert.Equal(new[] { idCerca, idVecina }.Order(), enviadasZona.Select(e => e.IdCuenta).Order());
        Assert.All(enviadasZona, e => Assert.Equal((TiposNotificacion.IncidenteCerca, id, ResultadosNotificacion.Enviado, host.Incidentes.Reloj.Now), (e.Tipo, e.IdIncidente, e.Resultado, e.Fecha)));
        Assert.DoesNotContain(enviadasZona, e => e.IdCuenta == idLejos || e.IdCuenta == idSinAvisos || e.IdCuenta == idReporta);
        Assert.All(host.Datos.DispositivosSnapshot().Where(d => d.TokenFcm is "token-cerca" or "token-vecina"), d => Assert.Equal(host.Incidentes.Reloj.Now, d.UltimoUso));
        // The reporter receives the state-change notice (T29), not the zone notice.
        var cambioEstado = Assert.Single(host.Sender.Envios, e => e.Mensaje.Datos.GetValueOrDefault("tipo") == TiposNotificacion.CambioEstadoReporte);
        Assert.Equal(["token-reporta"], cambioEstado.Tokens);
    }

    [Fact]
    public async Task The_number_of_rings_comes_from_configuration()
    {
        await using var host = await NotificacionesHost.StartAsync(new Dictionary<string, string?> { ["Notificaciones:AnillosH3"] = "2" });
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (lejos, idLejos) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(lejos, "Casa", AnilloDos);
        await host.RegistrarDispositivoOk(lejos, "token-lejos");
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "validar")).StatusCode);
        await host.EsperarProcesados(2);

        Assert.Equal(["token-lejos"], Assert.Single(host.Sender.Envios).Tokens);
        Assert.Equal(idLejos, Assert.Single(host.Datos.EnviadasSnapshot()).IdCuenta);
        Assert.Contains(host.Vecindad.Calls, c => c.K == 2);
    }

    [Fact]
    public async Task An_account_is_notified_once_per_incident_even_when_it_is_validated_and_then_derived()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var (cerca, idCerca) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(cerca, "Casa", MismaCelda);
        await host.GuardarLugarOk(cerca, "Trabajo", AnilloUno); // two places in the zone: still one notice
        await host.RegistrarDispositivoOk(cerca, "token-cerca");
        var entidad = await NotificacionesHost.Data(await host.Host.Send(HttpMethod.Post, "/api/admin/entidades", admin, new { nombre = "Entidad de prueba" }));
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "validar")).StatusCode);
        await host.EsperarProcesados(2);

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "derivar", new { idEntidad = entidad.GetProperty("idEntidad").GetInt32() })).StatusCode);
        await host.EsperarProcesados(5); // + IncidenteCerca and ReporteDerivado of the derivation

        Assert.Equal(["token-cerca"], Assert.Single(host.Sender.Envios).Tokens);
        Assert.Equal(idCerca, Assert.Single(host.Datos.EnviadasSnapshot()).IdCuenta);
    }

    [Fact]
    public async Task A_derived_incident_notifies_the_zone_too()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var entidad = await NotificacionesHost.Data(await host.Host.Send(HttpMethod.Post, "/api/admin/entidades", admin, new { nombre = "Entidad de prueba" }));
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "validar")).StatusCode);
        await host.EsperarProcesados(2);
        // Saved after the validation: the derivation is the first notice for this account.
        var (nueva, idNueva) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(nueva, "Casa", MismaCelda);
        await host.RegistrarDispositivoOk(nueva, "token-nueva");

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "derivar", new { idEntidad = entidad.GetProperty("idEntidad").GetInt32() })).StatusCode);
        await host.EsperarProcesados(5); // + IncidenteCerca and ReporteDerivado of the derivation

        Assert.Equal(["token-nueva"], Assert.Single(host.Sender.Envios).Tokens);
        Assert.Equal((idNueva, ResultadosNotificacion.Enviado), (Assert.Single(host.Datos.EnviadasSnapshot()).IdCuenta, host.Datos.EnviadasSnapshot()[0].Resultado));
    }

    [Fact]
    public async Task Rejected_and_merged_reports_notify_nobody()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (cerca, _) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(cerca, "Casa", MismaCelda);
        await host.RegistrarDispositivoOk(cerca, "token-cerca");
        var rechazado = await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        var destino = await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        var fusionado = await host.Incidentes.ReportarOk(reporta, Bache, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, rechazado, "rechazar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, fusionado, "fusionar", new { idIncidenteDestino = destino })).StatusCode);
        // A validation far from every place: the queue is FIFO, so once it is processed nothing earlier is left.
        var lejano = await host.Incidentes.ReportarOk(reporta, Bache, (-17.70, -63.10));
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, lejano, "validar")).StatusCode);
        await host.EsperarProcesados(8); // 4 ReportePendiente + ReporteRechazado + ReporteFusionado + IncidenteCerca + ReporteValidado

        Assert.Empty(host.Sender.Envios);
        Assert.Empty(host.Datos.EnviadasSnapshot());
    }

    [Fact]
    public async Task A_token_that_FCM_reports_as_unregistered_is_deactivated()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (cerca, idCerca) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(cerca, "Casa", MismaCelda);
        await host.RegistrarDispositivoOk(cerca, "token-viejo");
        await host.RegistrarDispositivoOk(cerca, "token-nuevo");
        host.Sender.Resultado = t => t == "token-viejo" ? EstadoEnvioPush.TokenInvalido : EstadoEnvioPush.Enviado;
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "validar")).StatusCode);
        await host.EsperarProcesados(2);

        var dispositivos = host.Datos.DispositivosSnapshot().ToDictionary(d => d.TokenFcm);
        Assert.False(dispositivos["token-viejo"].Activo);
        Assert.True(dispositivos["token-nuevo"].Activo);
        Assert.Equal(ResultadosNotificacion.Enviado, Assert.Single(host.Datos.EnviadasSnapshot()).Resultado);
        Assert.Empty(await host.Datos.ListarActivosDeCuentasAsync([Guid.NewGuid()], CancellationToken.None));
        Assert.Equal(["token-nuevo"], (await host.Datos.ListarActivosDeCuentasAsync([idCerca], CancellationToken.None)).Select(d => d.TokenFcm));
    }

    [Fact]
    public async Task An_account_in_the_zone_without_devices_is_recorded_and_nothing_is_sent()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (cerca, idCerca) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(cerca, "Casa", MismaCelda);
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "validar")).StatusCode);
        await host.EsperarProcesados(2);

        Assert.Empty(host.Sender.Envios);
        Assert.Equal((idCerca, ResultadosNotificacion.SinDispositivos), (Assert.Single(host.Datos.EnviadasSnapshot()).IdCuenta, host.Datos.EnviadasSnapshot()[0].Resultado));
    }

    [Fact]
    public async Task A_failing_sender_never_fails_the_report_or_the_validation()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, idValidador) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (cerca, idCerca) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(cerca, "Casa", MismaCelda);
        await host.RegistrarDispositivoOk(cerca, "token-cerca");
        await host.RegistrarDispositivoOk(validador, "token-validador", avisosPendientes: true);
        host.Sender.Throw = new HttpRequestException("FCM caído");

        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "validar")).StatusCode);
        await host.EsperarProcesados(2);

        Assert.Equal(EstadosIncidente.Validado, host.Incidentes.Incidentes.Get(id)!.Estado);
        Assert.Equal(new[] { (idValidador, ResultadosNotificacion.Fallido), (idCerca, ResultadosNotificacion.Fallido) }.Order(),
            host.Datos.EnviadasSnapshot().Select(e => (e.IdCuenta, e.Resultado)).Order());
        Assert.All(host.Datos.DispositivosSnapshot(), d => Assert.True(d.Activo));
    }

    [Fact]
    public async Task Without_FCM_configuration_the_real_sender_is_a_logged_no_op_and_the_result_is_recorded()
    {
        var handler = new FakeFcm();
        await using var host = await NotificacionesHost.StartAsync(services: s =>
            s.AddSingleton<IPushSender>(new FcmHttpV1Sender(new FcmOptions(), new HttpClient(handler), TimeProvider.System, NullLogger<FcmHttpV1Sender>.Instance)));
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (cerca, idCerca) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(cerca, "Casa", MismaCelda);
        await host.RegistrarDispositivoOk(cerca, "token-cerca");
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(validador, id, "validar")).StatusCode);
        await host.EsperarProcesados(2);

        Assert.Empty(handler.Requests);
        Assert.Equal((idCerca, ResultadosNotificacion.NoConfigurado), (Assert.Single(host.Datos.EnviadasSnapshot()).IdCuenta, host.Datos.EnviadasSnapshot()[0].Resultado));
        Assert.True(Assert.Single(host.Datos.DispositivosSnapshot()).Activo);
    }

    // ---- PT-47, V27 ----

    [Fact]
    public async Task A_new_pending_report_pushes_only_to_validators_who_opted_in_and_is_not_published_V27()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (conAviso, idConAviso) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (sinAviso, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (cuadrilla, _) = await host.Incidentes.ConRoles(RolesAlerta.Cuadrilla);
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var (ciudadana, _) = await host.Incidentes.Ciudadano();
        await host.RegistrarDispositivoOk(conAviso, "token-validador-con-aviso", avisosPendientes: true);
        await host.RegistrarDispositivoOk(sinAviso, "token-validador-sin-aviso", avisosPendientes: false);
        await host.RegistrarDispositivoOk(cuadrilla, "token-cuadrilla", avisosPendientes: true);
        await host.RegistrarDispositivoOk(admin, "token-admin", avisosPendientes: true);
        await host.RegistrarDispositivoOk(ciudadana, "token-ciudadana", avisosPendientes: true);

        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto, descripcion: "Frente a la casa de Ana");
        await host.EsperarProcesados(1);

        var (tokens, mensaje) = Assert.Single(host.Sender.Envios);
        Assert.Equal(["token-validador-con-aviso"], tokens);
        Assert.Equal(("Nuevo reporte para revisar", "Bache: revisalo en la bandeja de Alerta Cruceña.", true), (mensaje.Titulo, mensaje.Cuerpo, mensaje.Urgente));
        Assert.Equal(new Dictionary<string, string> { ["tipo"] = "ReportePendiente", ["idIncidente"] = id.ToString() }, mensaje.Datos.OrderBy(d => d.Key).ToDictionary());
        var enviada = Assert.Single(host.Datos.EnviadasSnapshot());
        Assert.Equal((TiposNotificacion.ReportePendiente, idConAviso, id, ResultadosNotificacion.Enviado), (enviada.Tipo, enviada.IdCuenta, enviada.IdIncidente, enviada.Resultado));
        // Not published until a validator reviews it (D25).
        var publico = await NotificacionesHost.Data(await host.Incidentes.Get(null, "/api/public/incidentes"));
        Assert.Empty(publico.GetProperty("features").EnumerateArray());
    }

    [Fact]
    public async Task A_validator_who_loses_the_role_stops_receiving_pending_reports()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (reporta, idReporta) = await host.Incidentes.Ciudadano();
        var (validador, idValidador) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        await host.RegistrarDispositivoOk(validador, "token-validador", avisosPendientes: true);
        await host.Host.Store.SetRolesAsync(idValidador, [RolesAlerta.Ciudadano], Guid.NewGuid(), DateTimeOffset.UtcNow, CancellationToken.None);

        await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        await host.EsperarProcesados(1);

        Assert.Empty(host.Sender.Envios);
        Assert.Empty(host.Datos.EnviadasSnapshot());
    }
}
