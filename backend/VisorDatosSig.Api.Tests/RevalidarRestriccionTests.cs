using System.Net;
using AlertaCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// <c>POST /api/restricciones/{id}/revalidar</c> (T12c, L22, L25-7): a validator maps a restriction that a graph reload
/// could not re-map to segments of the current snapshot, or expires it. Graph <c>dos_caminos</c>, snapshot 10 → 11.
/// </summary>
public sealed class RevalidarRestriccionTests
{
    private const int CalleAnegada = 1;
    private const string NoPendiente = "La restricción no existe o ya no está pendiente de re-validar.";

    /// <summary>A validated flooded street (restriction on 60, snapshot 10), then snapshot 11 is loaded without re-mapping it.</summary>
    private static async Task<(IncidentesHost Host, string Validador, Guid IdValidador, Guid Incidente, RestriccionTramo Vieja, CapturedLogs Logs)> Escenario()
    {
        var host = await IncidentesHost.StartAsync();
        var logs = new CapturedLogs();
        host.Host.App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().AddProvider(logs);
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, idValidador) = await host.ConRoles(RolesAlerta.Validador);
        var id = await host.ReportarOk(ciudadano, CalleAnegada, IncidentesHost.SobreTramo60);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar")).StatusCode);
        var vieja = Assert.Single(host.Restricciones.Filas);
        var fuente = (FakeArchivoGrafo)host.Host.App.Services.GetRequiredService<IArchivoGrafoVigenteSource>();
        fuente.Actual = Fixtures.Archivo("dos_caminos", id: 2, idInstantanea: 11);
        Assert.Equal(ResultadoRecarga.Cargado, await host.Grafos.RecargarAsync());
        return (host, validador, idValidador, id, vieja, logs);
    }

    private static Task<HttpResponseMessage> Revalidar(IncidentesHost host, string? bearer, long id, object body) =>
        host.Host.Send(HttpMethod.Post, $"/api/restricciones/{id}/revalidar", bearer, body);

    private static async Task<long[]> SinRemapear(IncidentesHost host, string bearer) =>
        (await IncidentesHost.Data(await host.Get(bearer, "/api/restricciones/sin-remapear"))).GetProperty("restricciones").EnumerateArray()
            .Select(r => r.GetProperty("idRestriccion").GetInt64()).ToArray();

    [Fact]
    public async Task Remapping_moves_the_restriction_to_current_segments_audits_it_and_takes_it_off_the_list()
    {
        var (host, validador, idValidador, incidente, vieja, logs) = await Escenario();
        await using var _ = host;
        Assert.Equal([vieja.IdRestriccion], await SinRemapear(host, validador));
        host.Reloj.Now = host.Reloj.Now.AddMinutes(30);

        var response = await Revalidar(host, validador, vieja.IdRestriccion, new { accion = "remapear", tramos = new[] { 61L, 62L, 61L } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await IncidentesHost.Data(response);
        Assert.Equal((vieja.IdRestriccion, false), (data.GetProperty("restriccion").GetProperty("idRestriccion").GetInt64(), data.GetProperty("restriccion").GetProperty("activa").GetBoolean()));
        Assert.Equal([61L, 62L], data.GetProperty("nuevas").EnumerateArray().Select(n => n.GetProperty("idTramo").GetInt64()));
        Assert.All(data.GetProperty("nuevas").EnumerateArray(), n => Assert.Equal((11, "Bloqueo", true), (n.GetProperty("idInstantanea").GetInt32(), n.GetProperty("tipo").GetString(), n.GetProperty("activa").GetBoolean())));
        Assert.False(host.Restricciones.Filas.Single(r => r.IdRestriccion == vieja.IdRestriccion).Activa);
        var nuevas = host.Restricciones.Filas.Where(r => r.IdRestriccion != vieja.IdRestriccion).ToArray();
        Assert.Equal(2, nuevas.Length);
        Assert.All(nuevas, n => Assert.Equal((11, (Guid?)incidente, RestrictionKind.Bloqueo, (uint?)null, host.Reloj.Now, vieja.Hasta, true),
            (n.IdInstantanea, n.IdIncidente, n.Tipo, n.Factor, n.Desde, n.Hasta, n.Activa)));
        // Routing applies them right away.
        Assert.Equal([61L, 62L], host.Grafos.Estado!.Restricciones.Select(r => r.IdTramo).Order());
        Assert.Empty(await SinRemapear(host, validador));
        Assert.Matches($"AlertaRestriccionRevalidada; userId=[^;]*; login=cuenta:{idValidador}; reason=restriccion:{vieja.IdRestriccion};accion:remapear;incidente:{incidente};tramos:61,62", logs.Output);

        var otraVez = await Revalidar(host, validador, vieja.IdRestriccion, new { accion = "expirar" });
        Assert.Equal(HttpStatusCode.NotFound, otraVez.StatusCode);
        Assert.Equal(NoPendiente, await AlertaHost.Detail(otraVez));
        Assert.Equal(3, host.Restricciones.Filas.Count);
    }

    [Fact]
    public async Task Expiring_takes_the_restriction_out_of_service_audits_it_and_takes_it_off_the_list()
    {
        var (host, validador, idValidador, incidente, vieja, logs) = await Escenario();
        await using var _ = host;

        var response = await Revalidar(host, validador, vieja.IdRestriccion, new { accion = "expirar" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await IncidentesHost.Data(response);
        Assert.False(data.GetProperty("restriccion").GetProperty("activa").GetBoolean());
        Assert.Empty(data.GetProperty("nuevas").EnumerateArray());
        Assert.False(Assert.Single(host.Restricciones.Filas).Activa);
        Assert.Empty(await SinRemapear(host, validador));
        Assert.Matches($"AlertaRestriccionRevalidada; userId=[^;]*; login=cuenta:{idValidador}; reason=restriccion:{vieja.IdRestriccion};accion:expirar;incidente:{incidente};tramos:", logs.Output);
    }

    [Fact]
    public async Task A_penalty_keeps_its_factor_when_it_is_remapped()
    {
        var (host, validador, _, incidente, vieja, _) = await Escenario();
        await using var _ = host;
        var penalizacion = host.Restricciones.Add(10, 61, RestrictionKind.Penalizacion, host.Reloj.Now, host.Reloj.Now.AddHours(4), factor: 2500, incidente: incidente);

        var response = await Revalidar(host, validador, penalizacion.IdRestriccion, new { accion = "remapear", tramos = new[] { 61L } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var nueva = host.Restricciones.Filas.Last();
        Assert.Equal((61L, 11, RestrictionKind.Penalizacion, (uint?)2500, penalizacion.Hasta), (nueva.IdTramo, nueva.IdInstantanea, nueva.Tipo, nueva.Factor, nueva.Hasta));
        Assert.Equal([vieja.IdRestriccion], await SinRemapear(host, validador));
    }

    [Theory]
    [InlineData("{}", "Indicá la acción: remapear (con los tramos nuevos) o expirar.")]
    [InlineData("{\"accion\":\"borrar\"}", "Indicá la acción: remapear (con los tramos nuevos) o expirar.")]
    [InlineData("{\"accion\":\"remapear\"}", "Indicá los tramos de la red vigente a los que pasa la restricción.")]
    [InlineData("{\"accion\":\"remapear\",\"tramos\":[]}", "Indicá los tramos de la red vigente a los que pasa la restricción.")]
    [InlineData("{\"accion\":\"remapear\",\"tramos\":[61,999]}", "El tramo 999 no existe en el grafo vigente.")]
    [InlineData("{\"accion\":\"expirar\",\"tramos\":[61]}", "Para expirar no indiques tramos.")]
    public async Task Invalid_requests_change_nothing(string json, string detalle)
    {
        var (host, validador, _, _, vieja, _) = await Escenario();
        await using var _ = host;
        var antes = host.Restricciones.Filas.ToArray();
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/restricciones/{vieja.IdRestriccion}/revalidar")
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", validador);

        var response = await host.Host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(detalle, await AlertaHost.Detail(response));
        Assert.Equal(antes, host.Restricciones.Filas.ToArray());
        Assert.Equal([vieja.IdRestriccion], await SinRemapear(host, validador));
    }

    [Fact]
    public async Task Too_many_segments_are_rejected_with_the_configured_maximum()
    {
        await using var host = await IncidentesHost.StartAsync(settings: new Dictionary<string, string?> { ["Ruteo:MaxTramosPorConsulta"] = "1" });
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var vieja = host.Restricciones.Add(9, 60, RestrictionKind.Bloqueo, host.Reloj.Now, null);

        var response = await Revalidar(host, validador, vieja.IdRestriccion, new { accion = "remapear", tramos = new[] { 61L, 62L } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Indicá hasta 1 tramos.", await AlertaHost.Detail(response));
        Assert.True(Assert.Single(host.Restricciones.Filas).Activa);
    }

    [Fact]
    public async Task Restrictions_of_the_current_snapshot_ended_or_unknown_are_not_pending()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var vigente = host.Restricciones.Add(10, 60, RestrictionKind.Bloqueo, host.Reloj.Now, null);
        var terminada = host.Restricciones.Add(9, 60, RestrictionKind.Bloqueo, host.Reloj.Now.AddHours(-3), host.Reloj.Now.AddHours(-1));
        var inactiva = host.Restricciones.Add(9, 61, RestrictionKind.Bloqueo, host.Reloj.Now, null, activa: false);

        foreach (var id in new[] { vigente.IdRestriccion, terminada.IdRestriccion, inactiva.IdRestriccion, 9999L })
        {
            var response = await Revalidar(host, validador, id, new { accion = "expirar" });
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(NoPendiente, await AlertaHost.Detail(response));
        }
        Assert.True(host.Restricciones.Filas.Single(r => r.IdRestriccion == vigente.IdRestriccion).Activa);
    }

    [Fact]
    public async Task Only_validators_and_admins_revalidate_and_without_a_graph_it_is_503()
    {
        var (host, _, _, _, vieja, _) = await Escenario();
        await using var _ = host;
        var (cuadrilla, _) = await host.ConRoles(RolesAlerta.Cuadrilla);
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);
        Assert.Equal(HttpStatusCode.Forbidden, (await Revalidar(host, cuadrilla, vieja.IdRestriccion, new { accion = "expirar" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Revalidar(host, null, vieja.IdRestriccion, new { accion = "expirar" })).StatusCode);
        Assert.True(Assert.Single(host.Restricciones.Filas).Activa);
        Assert.Equal(HttpStatusCode.OK, (await Revalidar(host, admin, vieja.IdRestriccion, new { accion = "expirar" })).StatusCode);

        await using var sinGrafo = await IncidentesHost.StartAsync(grafo: null);
        var (validador, _) = await sinGrafo.ConRoles(RolesAlerta.Validador);
        var otra = sinGrafo.Restricciones.Add(9, 60, RestrictionKind.Bloqueo, sinGrafo.Reloj.Now, null);
        var response = await Revalidar(sinGrafo, validador, otra.IdRestriccion, new { accion = "expirar" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(RuteoEndpoints.SinGrafo, await AlertaHost.Detail(response));
        Assert.True(Assert.Single(sinGrafo.Restricciones.Filas).Activa);
    }
}
