using System.Net;
using System.Text.Json;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>SignalR hub <c>/hubs/operacion</c> (Etapa 5, PT-20; V1, V27): authentication, groups per role, events and merge suggestions.</summary>
public sealed class OperacionHubTests
{
    private static readonly (double Lat, double Lon) Punto = IncidentesHost.SobreTramo60;
    private const int CalleAnegada = 1;
    private const int Bache = 6;

    [Fact]
    public async Task The_hub_requires_a_team_session_and_rejects_citizens_and_anonymous_connections()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();

        var (anonimo, statusAnonimo) = await HubTestClient.ConnectAsync(host.BaseAddress, null);
        Assert.Null(anonimo);
        Assert.Equal(HttpStatusCode.Unauthorized, statusAnonimo);
        var (deCiudadano, statusCiudadano) = await HubTestClient.ConnectAsync(host.BaseAddress, ciudadano);
        Assert.Null(deCiudadano);
        Assert.Equal(HttpStatusCode.Forbidden, statusCiudadano);
        var (falso, statusFalso) = await HubTestClient.ConnectAsync(host.BaseAddress, "token-invalido");
        Assert.Null(falso);
        Assert.Equal(HttpStatusCode.Unauthorized, statusFalso);
    }

    [Fact]
    public async Task A_new_report_reaches_validators_in_real_time_and_never_crews_or_citizens_V1()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, cuenta) = await host.Ciudadano();
        var (validadorToken, _) = await host.ConRoles(RolesAlerta.Validador);
        var (adminToken, _) = await host.ConRoles(RolesAlerta.Administrador);
        var (cuadrillaToken, _) = await host.ConRoles(RolesAlerta.Cuadrilla);
        await using var validador = (await HubTestClient.ConnectAsync(host.BaseAddress, validadorToken)).Client!;
        await using var admin = (await HubTestClient.ConnectAsync(host.BaseAddress, adminToken)).Client!;
        await using var cuadrilla = (await HubTestClient.ConnectAsync(host.BaseAddress, cuadrillaToken)).Client!;

        var reloj = System.Diagnostics.Stopwatch.StartNew();
        var id = await host.ReportarOk(ciudadano, CalleAnegada, Punto, "Agua hasta la rodilla", TestImages.Jpeg());
        var evento = await validador.EsperarAsync(EventosOperacion.IncidenteReportado);
        reloj.Stop();

        Assert.Equal(id, evento.GetProperty("incidente").GetProperty("id").GetGuid());
        Assert.Equal(("Pendiente", "Calle anegada", "AguaDrenaje"), (evento.GetProperty("incidente").GetProperty("estado").GetString(), evento.GetProperty("incidente").GetProperty("tipo").GetString(), evento.GetProperty("incidente").GetProperty("categoria").GetString()));
        Assert.Equal($"/api/incidentes/{id}/foto", evento.GetProperty("incidente").GetProperty("fotoUrl").GetString());
        Assert.Equal(JsonValueKind.Null, evento.GetProperty("sugerenciaFusion").ValueKind);
        Assert.DoesNotContain(cuenta.ToString(), evento.GetRawText());
        Assert.True(reloj.Elapsed < TimeSpan.FromSeconds(5), $"Tardó {reloj.Elapsed}.");
        await admin.EsperarAsync(EventosOperacion.IncidenteReportado);
        await Task.Delay(300);
        Assert.DoesNotContain(cuadrilla.Mensajes, m => m.Target == EventosOperacion.IncidenteReportado);
    }

    [Fact]
    public async Task State_changes_and_restrictions_reach_the_whole_team()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validadorToken, _) = await host.ConRoles(RolesAlerta.Validador);
        var (cuadrillaToken, _) = await host.ConRoles(RolesAlerta.Cuadrilla);
        await using var cuadrilla = (await HubTestClient.ConnectAsync(host.BaseAddress, cuadrillaToken)).Client!;
        var id = await host.ReportarOk(ciudadano, CalleAnegada, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validadorToken, id, "validar")).StatusCode);

        var cambio = await cuadrilla.EsperarAsync(EventosOperacion.IncidenteEstadoCambiado, e => e.GetProperty("estado").GetString() == "Validado");
        Assert.Equal((id, "Pendiente"), (cambio.GetProperty("id").GetGuid(), cambio.GetProperty("estadoAnterior").GetString()));
        var validado = await cuadrilla.EsperarAsync(EventosOperacion.IncidenteValidado);
        Assert.Equal(id, validado.GetProperty("incidente").GetProperty("id").GetGuid());
        var activada = await cuadrilla.EsperarAsync(EventosOperacion.RestriccionActivada);
        Assert.Equal((id, 60L), (activada.GetProperty("idIncidente").GetGuid(), activada.GetProperty("restricciones")[0].GetProperty("idTramo").GetInt64()));

        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validadorToken, id, "resolver")).StatusCode);
        await cuadrilla.EsperarAsync(EventosOperacion.IncidenteEstadoCambiado, e => e.GetProperty("estado").GetString() == "Resuelto");
        var levantada = await cuadrilla.EsperarAsync(EventosOperacion.RestriccionLevantada);
        Assert.Equal(id, levantada.GetProperty("idIncidente").GetGuid());
        Assert.Single(levantada.GetProperty("idsRestriccion").EnumerateArray());
    }

    [Fact]
    public async Task A_nearby_pending_report_of_the_same_type_is_suggested_for_merging_but_never_merged()
    {
        await using var host = await IncidentesHost.StartAsync(settings: new Dictionary<string, string?>
        {
            ["Incidentes:FusionDistanciaMetros"] = "50",
            ["Incidentes:FusionVentanaMinutos"] = "60"
        });
        var (ciudadano, _) = await host.Ciudadano();
        var (validadorToken, _) = await host.ConRoles(RolesAlerta.Validador);
        await using var validador = (await HubTestClient.ConnectAsync(host.BaseAddress, validadorToken)).Client!;
        var primero = await host.ReportarOk(ciudadano, Bache, Punto);
        await host.ReportarOk(ciudadano, CalleAnegada, Punto);                     // other type
        await host.ReportarOk(ciudadano, Bache, (-17.7801, -63.1784));             // ~64 m away

        host.Reloj.Now = host.Reloj.Now.AddMinutes(30);
        var cercano = await host.ReportarOk(ciudadano, Bache, (-17.7802, -63.1791)); // ~15 m away
        var evento = await validador.EsperarAsync(EventosOperacion.IncidenteReportado, e => e.GetProperty("incidente").GetProperty("id").GetGuid() == cercano);
        var sugerencia = evento.GetProperty("sugerenciaFusion");
        Assert.Equal(primero, sugerencia.GetProperty("id").GetGuid());
        Assert.Equal(host.Incidentes.Get(primero)!.CodigoSeguimiento, sugerencia.GetProperty("codigoSeguimiento").GetString());
        Assert.InRange(sugerencia.GetProperty("distanciaM").GetDouble(), 10, 20);
        Assert.Equal(EstadosIncidente.Pendiente, host.Incidentes.Get(primero)!.Estado);
        Assert.Equal(EstadosIncidente.Pendiente, host.Incidentes.Get(cercano)!.Estado);

        // Outside the time window there is no suggestion.
        host.Reloj.Now = host.Reloj.Now.AddMinutes(61);
        var tarde = await host.ReportarOk(ciudadano, Bache, Punto);
        var sinSugerencia = await validador.EsperarAsync(EventosOperacion.IncidenteReportado, e => e.GetProperty("incidente").GetProperty("id").GetGuid() == tarde);
        Assert.Equal(JsonValueKind.Null, sinSugerencia.GetProperty("sugerenciaFusion").ValueKind);
    }
}
