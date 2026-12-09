using System.Text.Json;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// T30: durable notification outbox. Every notification (validators, zone, reporter state change, crew order, rain
/// alert) is stored in <c>dbo.NotificacionesPendientes</c> before it is sent, so it survives a restart; a background
/// dispatcher sends it, retries failures with exponential backoff up to <c>Notificaciones:Outbox:MaxIntentos</c>, keeps
/// the per-account deduplication, still deactivates invalid tokens, and marks the row <c>NoConfigurado</c> (never
/// retried) when FCM is not configured. Driven with the in-memory outbox; the SQL outbox is proven in CI.
/// </summary>
public sealed class NotificacionOutboxTests
{
    private const int Bache = 6;
    private static readonly (double Lat, double Lon) Punto = (-17.7801, -63.179);

    private static readonly Dictionary<string, string?> Reintentos = new()
    {
        ["Notificaciones:Outbox:MaxIntentos"] = "3",
        ["Notificaciones:Outbox:RetrasoBaseSegundos"] = "60",
        ["Notificaciones:Outbox:IntervaloSegundos"] = "3600"
    };

    private static async Task<(NotificacionesHost Host, string Reporta)> ConValidador(string token = "token-validador", IReadOnlyDictionary<string, string?>? settings = null)
    {
        var host = await NotificacionesHost.StartAsync(settings ?? Reintentos);
        var (reporta, _) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        await host.RegistrarDispositivoOk(validador, token, avisosPendientes: true);
        return (host, reporta);
    }

    /// <summary>Moves the test clock and wakes the dispatcher, then waits for <paramref name="procesados"/> attempts.</summary>
    private static async Task Avanzar(NotificacionesHost host, TimeSpan tiempo, long procesados)
    {
        host.Incidentes.Reloj.Now += tiempo;
        host.Cola.Despertar();
        await host.EsperarProcesados(procesados);
    }

    private static async Task SinCambios(NotificacionesHost host, long procesados)
    {
        host.Cola.Despertar();
        await Task.Delay(300);
        Assert.Equal(procesados, host.Cola.Procesados);
    }

    [Fact]
    public async Task A_new_report_is_stored_in_the_outbox_before_sending_and_completed_afterwards()
    {
        var (host, reporta) = await ConValidador();
        await using var _ = host;

        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto, descripcion: "Frente a la casa de Ana");
        await host.EsperarProcesados(1);

        var fila = Assert.Single(host.Bandeja.Snapshot());
        Assert.Equal((TiposNotificacion.ReportePendiente, EstadosTrabajoNotificacion.Completado, 1, host.Incidentes.Reloj.Now, (string?)null),
            (fila.Tipo, fila.Estado, fila.Intentos, fila.FechaFin!.Value, fila.UltimoError));
        Assert.Equal(["token-validador"], Assert.Single(host.Sender.Envios).Tokens);
        // Only references: no account, coordinates, description or token in the stored row (§14.1).
        var datos = JsonDocument.Parse(fila.Datos).RootElement;
        Assert.Equal(id, datos.GetProperty("idIncidente").GetGuid());
        foreach (var privado in new[] { "Ana", "token-validador", "-17.78", "-63.17" }) Assert.DoesNotContain(privado, fila.Datos);
    }

    [Fact]
    public async Task A_row_left_by_a_stopped_process_is_sent_once_its_lease_ends()
    {
        var (host, reporta) = await ConValidador();
        await using var _ = host;
        await host.RegistrarDispositivoOk(reporta, "token-reporta");
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        await host.EsperarProcesados(1);
        host.Sender.Envios.Clear();

        // The previous process saved the rejection, stored its notification, took the row and stopped before sending.
        host.Incidentes.Incidentes.Filas[id] = host.Incidentes.Incidentes.Get(id)! with { Estado = EstadosIncidente.Rechazado };
        var idTrabajo = await host.Bandeja.AgregarAsync(SolicitudNotificacion.CambioEstado(id, EstadosIncidente.Rechazado), host.Incidentes.Reloj.Now, CancellationToken.None);
        host.Bandeja.Tomada(idTrabajo, host.Incidentes.Reloj.Now.AddMinutes(10), intentos: 1);

        await SinCambios(host, 1);
        Assert.Empty(host.Sender.Envios);

        await Avanzar(host, TimeSpan.FromMinutes(10), 2);
        var envio = Assert.Single(host.Sender.Envios);
        Assert.Equal(["token-reporta"], envio.Tokens);
        Assert.Equal((TiposNotificacion.CambioEstadoReporte, EstadosIncidente.Rechazado), (envio.Mensaje.Datos["tipo"], envio.Mensaje.Datos["estado"]));
        var fila = host.Bandeja.Snapshot().Single(f => f.IdTrabajo == idTrabajo);
        Assert.Equal((TiposNotificacion.ReporteRechazado, EstadosTrabajoNotificacion.Completado, 2), (fila.Tipo, fila.Estado, fila.Intentos));
    }

    [Fact]
    public async Task A_failed_send_is_retried_with_exponential_backoff_and_then_recorded_as_sent()
    {
        var (host, reporta) = await ConValidador();
        await using var _ = host;
        host.Sender.Resultado = _ => EstadoEnvioPush.Fallido;
        await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        await host.EsperarProcesados(1);
        var inicio = host.Incidentes.Reloj.Now;

        var fila = Assert.Single(host.Bandeja.Snapshot());
        Assert.Equal((EstadosTrabajoNotificacion.Pendiente, 1, inicio.AddSeconds(60), "Fallido"), (fila.Estado, fila.Intentos, fila.ProximoIntento, fila.UltimoError));
        Assert.Equal(ResultadosNotificacion.Fallido, Assert.Single(host.Datos.EnviadasSnapshot()).Resultado);

        // Not before the backoff.
        host.Incidentes.Reloj.Now = inicio.AddSeconds(59);
        await SinCambios(host, 1);
        Assert.Single(host.Sender.Envios);

        // Second attempt fails again: the wait doubles.
        await Avanzar(host, TimeSpan.FromSeconds(1), 2);
        fila = Assert.Single(host.Bandeja.Snapshot());
        Assert.Equal((EstadosTrabajoNotificacion.Pendiente, 2, inicio.AddSeconds(60 + 120)), (fila.Estado, fila.Intentos, fila.ProximoIntento));

        // Third attempt succeeds: the same NotificacionesEnviadas row becomes Enviado.
        host.Sender.Resultado = _ => EstadoEnvioPush.Enviado;
        await Avanzar(host, TimeSpan.FromSeconds(120), 3);
        Assert.Equal(3, host.Sender.Envios.Count);
        Assert.All(host.Sender.Envios, e => Assert.Equal(["token-validador"], e.Tokens));
        var enviada = Assert.Single(host.Datos.EnviadasSnapshot());
        Assert.Equal(ResultadosNotificacion.Enviado, enviada.Resultado);
        fila = Assert.Single(host.Bandeja.Snapshot());
        Assert.Equal((EstadosTrabajoNotificacion.Completado, 3, (string?)null), (fila.Estado, fila.Intentos, fila.UltimoError));
    }

    [Fact]
    public async Task After_the_maximum_attempts_the_row_is_Fallido_and_never_taken_again()
    {
        var (host, reporta) = await ConValidador();
        await using var _ = host;
        host.Sender.Resultado = _ => EstadoEnvioPush.Fallido;
        await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        await host.EsperarProcesados(1);
        await Avanzar(host, TimeSpan.FromSeconds(60), 2);
        await Avanzar(host, TimeSpan.FromSeconds(120), 3);

        var fila = Assert.Single(host.Bandeja.Snapshot());
        Assert.Equal((EstadosTrabajoNotificacion.Fallido, 3, host.Incidentes.Reloj.Now, "Fallido"), (fila.Estado, fila.Intentos, fila.FechaFin!.Value, fila.UltimoError));

        host.Incidentes.Reloj.Now = host.Incidentes.Reloj.Now.AddDays(1);
        await SinCambios(host, 3);
        Assert.Equal(3, host.Sender.Envios.Count);
    }

    [Fact]
    public async Task A_retry_only_resends_to_the_accounts_that_failed()
    {
        var (host, reporta) = await ConValidador("token-a");
        await using var _ = host;
        var (otro, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        await host.RegistrarDispositivoOk(otro, "token-b", avisosPendientes: true);
        host.Sender.Resultado = token => token == "token-b" ? EstadoEnvioPush.Fallido : EstadoEnvioPush.Enviado;
        await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        await host.EsperarProcesados(1);

        host.Sender.Resultado = _ => EstadoEnvioPush.Enviado;
        await Avanzar(host, TimeSpan.FromSeconds(60), 2);

        var envios = host.Sender.Envios.ToArray();
        Assert.Equal(2, envios.Length);
        Assert.Equal(["token-a", "token-b"], envios[0].Tokens.Order());
        Assert.Equal(["token-b"], envios[1].Tokens);
        Assert.All(host.Datos.EnviadasSnapshot(), e => Assert.Equal(ResultadosNotificacion.Enviado, e.Resultado));
        Assert.Equal(2, host.Datos.EnviadasSnapshot().Length);
        Assert.Equal(EstadosTrabajoNotificacion.Completado, Assert.Single(host.Bandeja.Snapshot()).Estado);
    }

    [Fact]
    public async Task An_invalid_token_is_still_deactivated_and_the_row_is_not_retried()
    {
        var (host, reporta) = await ConValidador();
        await using var _ = host;
        host.Sender.Resultado = _ => EstadoEnvioPush.TokenInvalido;
        await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        await host.EsperarProcesados(1);

        Assert.False(host.Datos.DispositivosSnapshot().Single(d => d.TokenFcm == "token-validador").Activo);
        Assert.Equal(EstadosTrabajoNotificacion.Completado, Assert.Single(host.Bandeja.Snapshot()).Estado);
        await Avanzar(host, TimeSpan.FromHours(1), 1);
        await SinCambios(host, 1);
    }

    [Fact]
    public async Task Without_FCM_the_row_is_marked_NoConfigurado_and_never_retried()
    {
        var (host, reporta) = await ConValidador();
        await using var _ = host;
        host.Sender.Configurado = false;
        host.Sender.Resultado = _ => EstadoEnvioPush.NoConfigurado;
        await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        await host.EsperarProcesados(1);

        var fila = Assert.Single(host.Bandeja.Snapshot());
        Assert.Equal((EstadosTrabajoNotificacion.NoConfigurado, 1), (fila.Estado, fila.Intentos));
        Assert.Equal(ResultadosNotificacion.NoConfigurado, Assert.Single(host.Datos.EnviadasSnapshot()).Resultado);
        host.Incidentes.Reloj.Now = host.Incidentes.Reloj.Now.AddDays(1);
        await SinCambios(host, 1);
    }

    [Fact]
    public async Task A_storage_failure_while_sending_is_retried_and_logged_by_type()
    {
        var (host, reporta) = await ConValidador();
        await using var _ = host;
        host.Datos.FallaUnaVezAlListarValidadores = new InvalidOperationException("SQL caído: Server=10.0.0.4");
        await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        await host.EsperarProcesados(1);

        var fila = Assert.Single(host.Bandeja.Snapshot());
        Assert.Equal((EstadosTrabajoNotificacion.Pendiente, 1, "InvalidOperationException"), (fila.Estado, fila.Intentos, fila.UltimoError));
        Assert.Empty(host.Sender.Envios);

        await Avanzar(host, TimeSpan.FromSeconds(60), 2);
        Assert.Equal(["token-validador"], Assert.Single(host.Sender.Envios).Tokens);
        Assert.Equal(EstadosTrabajoNotificacion.Completado, Assert.Single(host.Bandeja.Snapshot()).Estado);
    }

    [Fact]
    public async Task Finished_rows_are_purged_after_the_configured_days()
    {
        var settings = new Dictionary<string, string?>(Reintentos) { ["Notificaciones:Outbox:DiasConservacion"] = "7" };
        var (host, reporta) = await ConValidador(settings: settings);
        await using var _ = host;
        await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        await host.EsperarProcesados(1);
        Assert.Single(host.Bandeja.Snapshot());

        host.Incidentes.Reloj.Now = host.Incidentes.Reloj.Now.AddDays(6);
        host.Cola.Despertar();
        await Task.Delay(300);
        Assert.Single(host.Bandeja.Snapshot());

        host.Incidentes.Reloj.Now = host.Incidentes.Reloj.Now.AddDays(2);
        host.Cola.Despertar();
        var limite = DateTime.UtcNow.AddSeconds(5);
        while (host.Bandeja.Snapshot().Length > 0 && DateTime.UtcNow < limite) await Task.Delay(20);
        Assert.Empty(host.Bandeja.Snapshot());
    }

    [Fact]
    public async Task Every_notification_kind_goes_through_the_outbox()
    {
        await using var host = await NotificacionesHost.StartAsync(Reintentos);
        var (reporta, _) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (cerca, _) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(cerca, "Casa", Punto);
        await host.RegistrarDispositivoOk(cerca, "token-cerca");
        await host.RegistrarDispositivoOk(reporta, "token-reporta");
        var id = await host.Incidentes.ReportarOk(reporta, Bache, Punto);
        await host.Incidentes.Accion(validador, id, "validar");
        await host.EsperarProcesados(3);

        Assert.Equal([TiposNotificacion.ReportePendiente, TiposNotificacion.IncidenteCerca, TiposNotificacion.ReporteValidado],
            host.Bandeja.Snapshot().Select(f => f.Tipo));
        Assert.All(host.Bandeja.Snapshot(), f => Assert.Equal(EstadosTrabajoNotificacion.Completado, f.Estado));
        Assert.Equal(EstadosIncidente.Validado, JsonDocument.Parse(host.Bandeja.Snapshot()[2].Datos).RootElement.GetProperty("estadoIncidente").GetString());
    }
}
