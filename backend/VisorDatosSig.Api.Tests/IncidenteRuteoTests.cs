using System.Net;
using System.Text.Json;
using AlertaCore;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Validation → restrictions → route (V2, V3/V4, V22, V32; D29, D39) over the fixture graph <c>dos_caminos</c> through
/// the real native library, plus the background expiry job and the restrictions a reload could not re-map (L22).
/// </summary>
public sealed class IncidenteRuteoTests
{
    private static readonly (double Lat, double Lon) Punto = IncidentesHost.SobreTramo60;
    private static readonly (double Lat, double Lon) Origen = IncidentesHost.Origen;
    private static readonly (double Lat, double Lon) Destino = IncidentesHost.Destino;
    private const int CalleAnegada = 1;
    private const int SumideroTapado = 2;
    private const int CanalDesbordado = 3;
    private const int Bache = 6;
    private const int BasuraAcumulada = 9;

    [Fact]
    public async Task Validating_a_flooded_street_blocks_its_segment_and_the_route_changes_and_resolving_lifts_it_V2()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        Assert.Equal(new long[] { 61L, 60L, 62L }, (await host.Ruta(ciudadano, Origen, Destino)).Tramos);
        var id = await host.ReportarOk(ciudadano, CalleAnegada, Punto);
        // A pending report changes nothing (D25).
        Assert.Equal(new long[] { 61L, 60L, 62L }, (await host.Ruta(ciudadano, Origen, Destino)).Tramos);

        var response = await host.Accion(validador, id, "validar");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var restriccion = Assert.Single(host.Restricciones.Filas);
        Assert.Equal((60L, 10, (Guid?)id, RestrictionKind.Bloqueo, (uint?)null, true), (restriccion.IdTramo, restriccion.IdInstantanea, restriccion.IdIncidente, restriccion.Tipo, restriccion.Factor, restriccion.Activa));
        Assert.Equal((host.Reloj.Now, (DateTimeOffset?)host.Reloj.Now.AddHours(6)), (restriccion.Desde, restriccion.Hasta));
        var dto = Assert.Single((await IncidentesHost.Data(response)).GetProperty("restricciones").EnumerateArray());
        Assert.Equal((60L, "Bloqueo"), (dto.GetProperty("idTramo").GetInt64(), dto.GetProperty("tipo").GetString()));
        Assert.Equal(new long[] { 61L, 62L }, (await host.Ruta(ciudadano, Origen, Destino)).Tramos);

        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "resolver")).StatusCode);

        Assert.False(Assert.Single(host.Restricciones.Filas).Activa);
        Assert.Equal((EstadosIncidente.Resuelto, (DateTimeOffset?)host.Reloj.Now), (host.Incidentes.Get(id)!.Estado, host.Incidentes.Get(id)!.FechaCierre));
        Assert.Equal(new long[] { 61L, 60L, 62L }, (await host.Ruta(ciudadano, Origen, Destino)).Tramos);
    }

    [Fact]
    public async Task The_validator_can_choose_the_segments_and_an_unknown_segment_is_rejected()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var id = await host.ReportarOk(ciudadano, CalleAnegada, Punto);

        var desconocido = await host.Accion(validador, id, "validar", new { tramos = new[] { 60L, 999L } });
        Assert.Equal(HttpStatusCode.BadRequest, desconocido.StatusCode);
        Assert.Equal("El tramo 999 no existe en el grafo vigente.", await AlertaHost.Detail(desconocido));
        Assert.DoesNotContain(host.Restricciones.Filas, r => r.Activa);
        Assert.Equal(EstadosIncidente.Pendiente, host.Incidentes.Get(id)!.Estado);

        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar", new { tramos = new[] { 61L, 62L } })).StatusCode);
        Assert.Equal(new long[] { 61L, 62L }, host.Restricciones.Filas.Where(r => r.Activa).Select(r => r.IdTramo).Order());
        // Origin and destination lie on the blocked segments: no route, never a straight line.
        Assert.Equal("SinRuta", (await host.Ruta(ciudadano, Origen, Destino)).Resultado);
    }

    [Fact]
    public async Task The_detail_suggests_the_segments_a_validation_would_restrict()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var anegada = await host.ReportarOk(ciudadano, CalleAnegada, Punto);
        var bache = await host.ReportarOk(ciudadano, Bache, Punto);

        var detalle = await IncidentesHost.Data(await host.Get(validador, $"/api/incidentes/{anegada}"));
        Assert.Equal(new long[] { 60L }, detalle.GetProperty("tramosSugeridos").EnumerateArray().Select(t => t.GetInt64()));
        Assert.Equal("Bloqueo", detalle.GetProperty("incidente").GetProperty("restriccionRuteo").GetString());
        Assert.Empty((await IncidentesHost.Data(await host.Get(validador, $"/api/incidentes/{bache}"))).GetProperty("tramosSugeridos").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(ciudadano, $"/api/incidentes/{anegada}")).StatusCode);
    }

    [Theory]
    [InlineData(Bache)]
    [InlineData(BasuraAcumulada)]
    public async Task Validating_a_type_that_does_not_block_creates_no_restriction_and_the_route_does_not_change_V22(int idTipo)
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var id = await host.ReportarOk(ciudadano, idTipo, Punto);

        var response = await host.Accion(validador, id, "validar", new { tramos = new[] { 60L } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(EstadosIncidente.Validado, host.Incidentes.Get(id)!.Estado);
        Assert.Empty(host.Restricciones.Filas);
        Assert.Empty((await IncidentesHost.Data(response)).GetProperty("restricciones").EnumerateArray());
        Assert.Equal(new long[] { 61L, 60L, 62L }, (await host.Ruta(ciudadano, Origen, Destino)).Tramos);
    }

    [Theory]
    [InlineData(CanalDesbordado)]
    [InlineData(SumideroTapado)]
    public async Task Overflowing_canals_and_clogged_drains_penalize_the_segments_within_the_radius_V32(int idTipo)
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        await host.ConfigurarPenalizacion(idTipo, factor: 3000, radioM: 40);
        var id = await host.ReportarOk(ciudadano, idTipo, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar")).StatusCode);

        // Only 60 is within 40 m of the point (61 and 62 are about 70 m away): Penalizacion, never Bloqueo.
        var restriccion = Assert.Single(host.Restricciones.Filas);
        Assert.Equal((60L, RestrictionKind.Penalizacion, (uint?)3000, (Guid?)id), (restriccion.IdTramo, restriccion.Tipo, restriccion.Factor, restriccion.IdIncidente));
        // The route avoids the penalized segment because there is a reasonable alternative.
        Assert.Equal(new long[] { 61L, 62L }, (await host.Ruta(ciudadano, Origen, Destino)).Tramos);
    }

    [Fact]
    public async Task A_penalty_over_every_segment_never_gives_SinRuta_V32()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        await host.ConfigurarPenalizacion(CanalDesbordado, factor: 50_000, radioM: 500);
        var id = await host.ReportarOk(ciudadano, CanalDesbordado, Punto);

        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar")).StatusCode);

        Assert.Equal(new long[] { 60L, 61L, 62L }, host.Restricciones.Filas.Select(r => r.IdTramo).Order());
        Assert.All(host.Restricciones.Filas, r => Assert.Equal(RestrictionKind.Penalizacion, r.Tipo));
        var (resultado, tramos) = await host.Ruta(ciudadano, Origen, Destino);
        Assert.Equal("Ruta", resultado);
        Assert.NotEmpty(tramos);
    }

    [Fact]
    public async Task A_penalizing_type_without_factor_or_radius_cannot_be_validated_until_configured()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var id = await host.ReportarOk(ciudadano, CanalDesbordado, Punto);

        var response = await host.Accion(validador, id, "validar");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("El tipo Canal desbordado todavía no tiene factor y radio de penalización. Pedile a una persona administradora que los configure.", await AlertaHost.Detail(response));
        Assert.Empty(host.Restricciones.Filas);
        Assert.Equal(EstadosIncidente.Pendiente, host.Incidentes.Get(id)!.Estado);
    }

    [Fact]
    public async Task Without_a_loaded_graph_a_blocking_validation_answers_503_and_a_bache_still_validates()
    {
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var anegada = await host.ReportarOk(ciudadano, CalleAnegada, Punto);
        var bache = await host.ReportarOk(ciudadano, Bache, Punto);

        var response = await host.Accion(validador, anegada, "validar");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(RuteoEndpoints.SinGrafo, await AlertaHost.Detail(response));
        Assert.Equal(EstadosIncidente.Pendiente, host.Incidentes.Get(anegada)!.Estado);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, bache, "validar")).StatusCode);
    }

    [Fact]
    public async Task When_the_duration_ends_the_job_expires_the_incident_and_lifts_its_restriction_V3_V4()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var t0 = host.Reloj.Now;
        var id = await host.ReportarOk(ciudadano, CalleAnegada, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar", new { vigenciaHoras = 2 })).StatusCode);
        Assert.Equal(new long[] { 61L, 62L }, (await host.Ruta(ciudadano, Origen, Destino)).Tramos);

        host.Reloj.Now = t0.AddHours(2).AddMinutes(-1);
        Assert.Equal(0, await host.Servicio.ExpirarVencidosAsync());
        Assert.Equal(new long[] { 61L, 62L }, (await host.Ruta(ciudadano, Origen, Destino)).Tramos);

        host.Reloj.Now = t0.AddHours(2);
        Assert.Equal(1, await host.Servicio.ExpirarVencidosAsync());

        Assert.Equal((EstadosIncidente.Expirado, (DateTimeOffset?)t0.AddHours(2)), (host.Incidentes.Get(id)!.Estado, host.Incidentes.Get(id)!.FechaCierre));
        Assert.False(Assert.Single(host.Restricciones.Filas).Activa);
        Assert.Equal(new long[] { 61L, 60L, 62L }, (await host.Ruta(ciudadano, Origen, Destino)).Tramos);
        Assert.Empty((await IncidentesHost.Data(await host.Get(null, "/api/public/incidentes"))).GetProperty("features").EnumerateArray());
        // Running again does nothing.
        Assert.Equal(0, await host.Servicio.ExpirarVencidosAsync());
    }

    [Fact]
    public async Task The_hosted_service_expires_on_its_own_V4()
    {
        await using var host = await IncidentesHost.StartAsync(settings: new Dictionary<string, string?> { ["Incidentes:IntervaloExpiracionSegundos"] = "1" });
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var id = await host.ReportarOk(ciudadano, CalleAnegada, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar", new { vigenciaHoras = 1 })).StatusCode);

        host.Reloj.Now = host.Reloj.Now.AddHours(1);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (host.Incidentes.Get(id)!.Estado != EstadosIncidente.Expirado && DateTime.UtcNow < deadline) await Task.Delay(100);

        Assert.Equal(EstadosIncidente.Expirado, host.Incidentes.Get(id)!.Estado);
        Assert.False(Assert.Single(host.Restricciones.Filas).Activa);
    }

    [Fact]
    public async Task New_evidence_renews_the_restrictions_of_a_derived_blocking_incident()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);
        var entidad = (await IncidentesHost.Data(await host.Host.Send(HttpMethod.Post, "/api/admin/entidades", admin, new { nombre = "Entidad de prueba" }))).GetProperty("idEntidad").GetInt32();
        var t0 = host.Reloj.Now;
        var id = await host.ReportarOk(ciudadano, CalleAnegada, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "derivar", new { idEntidad = entidad })).StatusCode);
        // Deriving does not change restrictions.
        Assert.Single(host.Restricciones.Filas, r => r.Activa);

        host.Reloj.Now = t0.AddHours(5);
        var nuevo = await host.ReportarOk(ciudadano, CalleAnegada, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, nuevo, "fusionar", new { idIncidenteDestino = id })).StatusCode);

        Assert.Equal(t0.AddHours(11), host.Incidentes.Get(id)!.VigenteHasta);
        var activa = Assert.Single(host.Restricciones.Filas, r => r.Activa);
        Assert.Equal((60L, (Guid?)id, (DateTimeOffset?)t0.AddHours(11)), (activa.IdTramo, activa.IdIncidente, activa.Hasta));
        host.Reloj.Now = t0.AddHours(7);
        Assert.Equal(0, await host.Servicio.ExpirarVencidosAsync());
        Assert.Equal(new long[] { 61L, 62L }, (await host.Ruta(ciudadano, Origen, Destino)).Tramos);
    }

    [Fact]
    public async Task Restrictions_that_a_reload_could_not_remap_are_shown_to_the_team_L22()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var id = await host.ReportarOk(ciudadano, CalleAnegada, Punto);
        // Validated against snapshot 10; a later snapshot (11) is loaded and the restriction was not re-mapped.
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar")).StatusCode);
        host.Restricciones.Add(10, 61, RestrictionKind.Bloqueo, host.Reloj.Now.AddHours(-3), host.Reloj.Now.AddHours(-1), incidente: id); // already ended
        host.Restricciones.Add(10, 62, RestrictionKind.Bloqueo, host.Reloj.Now, null, activa: false);                                       // expired
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(ciudadano, "/api/restricciones/sin-remapear")).StatusCode);
        Assert.Empty((await IncidentesHost.Data(await host.Get(validador, "/api/restricciones/sin-remapear"))).GetProperty("restricciones").EnumerateArray());

        host.Restricciones.Filas.Clear();
        host.Restricciones.Add(10, 60, RestrictionKind.Bloqueo, host.Reloj.Now, host.Reloj.Now.AddHours(6), incidente: id);
        host.Restricciones.Add(11, 60, RestrictionKind.Bloqueo, host.Reloj.Now, null);
        var fuente = (FakeArchivoGrafo)host.Host.App.Services.GetService(typeof(IArchivoGrafoVigenteSource))!;
        fuente.Actual = Fixtures.Archivo("dos_caminos", id: 2, idInstantanea: 11);
        Assert.Equal(ResultadoRecarga.Cargado, await host.Grafos.RecargarAsync());

        var response = await host.Get(validador, "/api/restricciones/sin-remapear");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await IncidentesHost.Data(response);
        Assert.Equal(11, data.GetProperty("idInstantanea").GetInt32());
        var item = Assert.Single(data.GetProperty("restricciones").EnumerateArray());
        Assert.Equal((60L, 10, "Bloqueo"), (item.GetProperty("idTramo").GetInt64(), item.GetProperty("idInstantanea").GetInt32(), item.GetProperty("tipo").GetString()));
        var incidente = item.GetProperty("incidente");
        Assert.Equal(id, incidente.GetProperty("id").GetGuid());
        Assert.Equal(("Validado", "Calle anegada"), (incidente.GetProperty("estado").GetString(), incidente.GetProperty("tipo").GetString()));
        Assert.Equal(host.Incidentes.Get(id)!.CodigoSeguimiento, incidente.GetProperty("codigoSeguimiento").GetString());
        // The inbox carries the count so the team sees it without asking.
        var bandeja = await IncidentesHost.Data(await host.Get(validador, "/api/incidentes"));
        Assert.Equal(1, bandeja.GetProperty("restriccionesSinRemapear").GetInt32());
    }
    [Fact]
    public async Task Two_concurrent_resolutions_of_the_same_incident_let_exactly_one_win_and_the_other_gets_409()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var (cuadrilla, _) = await host.ConRoles(RolesAlerta.Cuadrilla);
        var id = await host.ReportarOk(ciudadano, CalleAnegada, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar")).StatusCode);

        var respuestas = await Task.WhenAll(host.Accion(validador, id, "resolver"), host.Accion(cuadrilla, id, "resolver"));

        Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }, respuestas.Select(r => r.StatusCode).Order());
        var perdedora = respuestas.Single(r => r.StatusCode == HttpStatusCode.Conflict);
        var detalle = await AlertaHost.Detail(perdedora);
        Assert.True(detalle is "El incidente cambió mientras lo revisabas. Actualizá la bandeja y volvé a intentar." or "No se puede resolver un incidente en estado Resuelto.", detalle);
        Assert.Equal(EstadosIncidente.Resuelto, host.Incidentes.Get(id)!.Estado);
        Assert.DoesNotContain(host.Restricciones.Filas, r => r.Activa);
    }

    [Fact]
    public void Twin_carriageway_detection_includes_parallel_carriageway_and_ignores_perpendicular_or_connected_segments()
    {
        static Coord C(double lat, double lon) => new((int)Math.Round(lat * 1e7), (int)Math.Round(lon * 1e7));
        // Primary carriageway along -17.78000 (east-west); twin carriageway ~16 m south (-17.780145).
        // Connected continuation shares the east endpoint; perpendicular side street crosses at 90 deg.
        var geometria = new Dictionary<long, Coord[]>
        {
            [100] = [C(-17.78000, -63.18000), C(-17.78000, -63.17800)],
            [101] = [C(-17.780145, -63.17800), C(-17.780145, -63.18000)],
            [102] = [C(-17.78000, -63.17800), C(-17.78000, -63.17600)],
            [103] = [C(-17.78050, -63.17900), C(-17.77950, -63.17900)],
            [104] = [C(-17.78050, -63.18000), C(-17.78050, -63.17800)], // parallel but ~55 m away
        };

        var tramos = IncidenteService.ConCalzadasGemelas(geometria, 100, -17.78005, -63.17900);

        Assert.Equal(new long[] { 100, 101 }, tramos);
    }
}
