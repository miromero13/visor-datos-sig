using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using AlertaCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ProjNet.CoordinateSystems;
using ProjNet.CoordinateSystems.Transformations;
using Xunit;
using Xunit.Abstractions;

namespace VisorDatosSig.Api.Tests;

/// <summary>Graph loading (SHA-256, hot swap), restriction management and the geometry helpers of the routing API.</summary>
public sealed class GrafoVigenteServiceTests(ITestOutputHelper output)
{
    private static (GrafoVigenteService Servicio, FakeArchivoGrafo Fuente, InMemoryRestricciones Restricciones, CapturedLogs Logs) Servicio(string? grafo = "dos_caminos", string? directorio = null)
    {
        var fuente = new FakeArchivoGrafo { Actual = grafo is null ? null : Fixtures.Archivo(grafo) };
        var restricciones = new InMemoryRestricciones();
        var logs = new CapturedLogs();
        var factory = LoggerFactory.Create(b => b.AddProvider(logs));
        var servicio = new GrafoVigenteService(fuente, restricciones, new RuteoOptions { DirectorioGrafo = directorio ?? Fixtures.Directory }, TimeProvider.System, factory.CreateLogger<GrafoVigenteService>());
        return (servicio, fuente, restricciones, logs);
    }

    [Fact]
    public async Task The_current_file_is_loaded_after_checking_size_and_sha256()
    {
        var (servicio, _, _, _) = Servicio();
        Assert.Null(servicio.Estado);
        Assert.Equal(ResultadoRecarga.Cargado, await servicio.RecargarAsync());
        var estado = servicio.Estado!;
        Assert.Equal(3u, estado.Grafo.Grafo.Info.NodeCount);
        Assert.Equal(1_765_152_000, estado.Grafo.Grafo.Info.OsmSnapshotUnix);
        Assert.Equal(File.ReadAllBytes(Fixtures.PathOf("dos_caminos")), estado.Grafo.Bytes.ToArray());
        Assert.Equal(ResultadoRecarga.SinCambios, await servicio.RecargarAsync());
        Assert.Same(estado.Grafo, servicio.Estado!.Grafo);
    }

    [Theory]
    [InlineData("suma")]
    [InlineData("tamano")]
    [InlineData("ruta")]
    [InlineData("directorio")]
    public async Task A_file_that_does_not_match_the_registry_is_never_loaded(string caso)
    {
        var (servicio, fuente, _, logs) = Servicio(directorio: caso == "directorio" ? Path.Combine(Path.GetTempPath(), "no-existe-" + Guid.NewGuid().ToString("N")) : null);
        fuente.Actual = caso switch
        {
            "suma" => Fixtures.Archivo("dos_caminos", suma: new string('0', 64)),
            "tamano" => Fixtures.Archivo("dos_caminos", tamano: 317),
            "ruta" => Fixtures.Archivo("dos_caminos") with { Ruta = "grafos/no-existe.graph" },
            _ => Fixtures.Archivo("dos_caminos")
        };
        Assert.Equal(ResultadoRecarga.Rechazado, await servicio.RecargarAsync());
        Assert.Null(servicio.Estado);
        Assert.Contains("AlertaGrafo", logs.Output);
    }

    [Fact]
    public async Task A_new_current_file_is_hot_swapped_and_a_bad_one_keeps_the_previous_graph()
    {
        var (servicio, fuente, restricciones, _) = Servicio();
        await servicio.RecargarAsync();
        var anterior = servicio.Estado!;
        restricciones.Add(20, 40, RestrictionKind.Bloqueo, DateTimeOffset.UtcNow.AddHours(-1), null);

        fuente.Actual = Fixtures.Archivo("topologia", id: 2, idInstantanea: 20);
        Assert.Equal(ResultadoRecarga.Cargado, await servicio.RecargarAsync());
        var nuevo = servicio.Estado!;
        Assert.Equal(2, nuevo.Grafo.Archivo.IdArchivoGrafo);
        Assert.Equal(11u, nuevo.Grafo.Grafo.Info.NodeCount);
        Assert.Equal([40L], nuevo.Restricciones.Select(r => r.IdTramo).ToArray());
        // A request that still holds the previous graph keeps working after the swap.
        var r = anterior.Grafo.Grafo.RoutePoints(new Coord(-177_801_000, -631_799_000), new Coord(-177_801_000, -631_781_000), 25_000);
        Assert.Equal(RouteStatus.Ok, r.Status);

        fuente.Actual = Fixtures.Archivo("grilla", id: 3, idInstantanea: 30, suma: new string('a', 64));
        Assert.Equal(ResultadoRecarga.Rechazado, await servicio.RecargarAsync());
        Assert.Same(nuevo.Grafo, servicio.Estado!.Grafo);

        fuente.Throw = new InvalidOperationException("sin base");
        Assert.Equal(ResultadoRecarga.Error, await servicio.RecargarAsync());
        Assert.Same(nuevo.Grafo, servicio.Estado!.Grafo);

        fuente.Throw = null;
        fuente.Actual = null;
        Assert.Equal(ResultadoRecarga.SinArchivo, await servicio.RecargarAsync());
        Assert.Same(nuevo.Grafo, servicio.Estado!.Grafo);
    }

    [Fact]
    public async Task Restrictions_are_managed_against_the_loaded_snapshot_and_refresh_the_routing_state()
    {
        var (servicio, _, restricciones, _) = Servicio();
        var gestion = new RestriccionService(servicio, restricciones, TimeProvider.System);
        await Assert.ThrowsAsync<GrafoNoDisponibleException>(() => gestion.AgregarAsync(new NuevaRestriccion(60, RestrictionKind.Bloqueo, null, DateTimeOffset.UtcNow, null)));
        await servicio.RecargarAsync();
        var ahora = DateTimeOffset.UtcNow;

        await Assert.ThrowsAsync<ArgumentException>(() => gestion.AgregarAsync(new NuevaRestriccion(999, RestrictionKind.Bloqueo, null, ahora, null)));
        await Assert.ThrowsAsync<ArgumentException>(() => gestion.AgregarAsync(new NuevaRestriccion(60, RestrictionKind.Penalizacion, 999, ahora, null)));
        await Assert.ThrowsAsync<ArgumentException>(() => gestion.AgregarAsync(new NuevaRestriccion(60, RestrictionKind.Penalizacion, null, ahora, null)));
        await Assert.ThrowsAsync<ArgumentException>(() => gestion.AgregarAsync(new NuevaRestriccion(60, RestrictionKind.Bloqueo, 2000, ahora, null)));
        await Assert.ThrowsAsync<ArgumentException>(() => gestion.AgregarAsync(new NuevaRestriccion(60, RestrictionKind.Bloqueo, null, ahora, ahora)));
        Assert.Empty(restricciones.Filas);
        Assert.Empty(servicio.Estado!.Restricciones);

        var incidente = Guid.NewGuid();
        var bloqueo = await gestion.AgregarAsync(new NuevaRestriccion(60, RestrictionKind.Bloqueo, null, ahora.AddMinutes(-1), ahora.AddHours(1), incidente));
        var penal = await gestion.AgregarAsync(new NuevaRestriccion(61, RestrictionKind.Penalizacion, 2000, ahora.AddMinutes(-1), null));
        Assert.Equal(10, bloqueo.IdInstantanea);
        Assert.Equal(incidente, bloqueo.IdIncidente);
        Assert.Equal([60L, 61L], servicio.Estado!.Restricciones.Select(r => r.IdTramo).ToArray());
        var listadas = (await gestion.ListarActivasAsync()).Select(r => r.IdTramo).ToArray();
        Assert.Equal(new[] { 60L, 61L }, listadas);

        Assert.True(await gestion.ExpirarAsync(bloqueo.IdRestriccion));
        Assert.False(await gestion.ExpirarAsync(bloqueo.IdRestriccion));
        Assert.Equal([61L], servicio.Estado!.Restricciones.Select(r => r.IdTramo).ToArray());
        var activas = (await gestion.ListarActivasAsync()).Select(r => r.IdRestriccion).ToArray();
        Assert.Equal(new[] { penal.IdRestriccion }, activas);
    }

    [Fact]
    public async Task A_restriction_added_through_the_service_diverts_the_next_route_and_expiring_it_restores_osrm()
    {
        await using var host = await RuteoHost.StartAsync();
        var token = await host.Ciudadano();
        object Cuerpo() => new
        {
            origen = RuteoHost.Punto(-17.7801, -63.1799),
            destino = RuteoHost.Punto(-17.7801, -63.1781),
            osrm = RuteoHost.Linea((-17.7801, -63.1799), (-17.78, -63.18), (-17.78, -63.178), (-17.7801, -63.1781)),
            canal = "App"
        };
        Assert.Equal("osrm", (await RuteoHost.Data(await host.Ruta(token, Cuerpo()))).GetProperty("motor").GetString());
        var r = await host.Gestion.AgregarAsync(new NuevaRestriccion(60, RestrictionKind.Bloqueo, null, DateTimeOffset.UtcNow.AddMinutes(-1), null));
        Assert.Equal("grafo", (await RuteoHost.Data(await host.Ruta(token, Cuerpo()))).GetProperty("motor").GetString());
        await host.Gestion.ExpirarAsync(r.IdRestriccion);
        Assert.Equal("osrm", (await RuteoHost.Data(await host.Ruta(token, Cuerpo()))).GetProperty("motor").GetString());
    }

    [Fact]
    public async Task The_api_starts_and_answers_routes_after_a_hot_swap()
    {
        await using var host = await RuteoHost.StartAsync();
        host.Fuente.Actual = Fixtures.Archivo("topologia", id: 2, idInstantanea: 20);
        Assert.Equal(ResultadoRecarga.Cargado, await host.Grafos.RecargarAsync());
        var token = await host.Ciudadano();
        var data = await RuteoHost.Data(await host.Ruta(token, new { origen = RuteoHost.Punto(-17.786, -63.17975), destino = RuteoHost.Punto(-17.786, -63.17925), canal = "App" }));
        Assert.Equal([40L], RuteoHost.Tramos(data));
        var meta = await RuteoHost.Data(await host.Host.Send(HttpMethod.Get, "/api/grafo/vigente", await host.ConRoles(RolesAlerta.Validador)));
        Assert.Equal(2, meta.GetProperty("idArchivoGrafo").GetInt32());
    }

    // ---- Geometría ----

    [Fact]
    public void Segment_geometry_is_read_from_the_graph_file()
    {
        var geometria = GrafoGeometria.Leer(File.ReadAllBytes(Fixtures.PathOf("dos_caminos")));
        Assert.Equal([60L, 61L, 62L], geometria.Keys.Order().ToArray());
        Assert.Equal([new Coord(-177_800_000, -631_800_000), new Coord(-177_800_000, -631_780_000)], geometria[60]);
        var conVertices = GrafoGeometria.Leer(File.ReadAllBytes(Fixtures.PathOf("geometria")));
        Assert.Equal(
            [new Coord(-177_800_000, -631_760_000), new Coord(-177_810_000, -631_758_000), new Coord(-177_820_000, -631_760_000)],
            conVertices[8]);
        Assert.Equal(5, conVertices[7].Length);
        Assert.Throws<InvalidDataException>(() => GrafoGeometria.Leer(new byte[200]));
    }

    [Theory]
    [InlineData(-17.7834, -63.1821)]
    [InlineData(-17.8320, -63.1260)]
    [InlineData(-17.72, -63.24)]
    public void Utm_20s_matches_projnet(double lat, double lon)
    {
        var transform = new CoordinateTransformationFactory().CreateFromCoordinateSystems(GeographicCoordinateSystem.WGS84, ProjectedCoordinateSystem.WGS84_UTM(20, false));
        var expected = transform.MathTransform.Transform([lon, lat]);
        var (x, y) = Utm20S.Proyectar(lat, lon);
        Assert.InRange(Math.Abs(x - expected[0]), 0, 0.001);
        Assert.InRange(Math.Abs(y - expected[1]), 0, 0.001);
    }

    [Fact]
    public void Encoded_polylines_decode_like_the_reference_example()
    {
        var points = GeometriaOsrm.Decodificar("_p~iF~ps|U_ulLnnqC_mqNvxq`@", 5);
        Assert.Equal([(38.5, -120.2), (40.7, -120.95), (43.252, -126.453)], points);
        var six = RuteoHost.Polilinea(6, (-17.7834, -63.1821), (-17.832, -63.126));
        Assert.Equal([(-17.7834, -63.1821), (-17.832, -63.126)], GeometriaOsrm.Decodificar(six, 6));
        Assert.Null(GeometriaOsrm.Leer(JsonDocument.Parse("\"_p~iF\"").RootElement, 5));
    }

    [Fact]
    public void Only_a_route_along_the_interior_of_a_segment_crosses_it()
    {
        var geometria = GrafoGeometria.Leer(File.ReadAllBytes(Fixtures.PathOf("dos_caminos")));
        // Along 60.
        Assert.True(CruceRestricciones.Cruza([(-17.78, -63.18), (-17.78, -63.178)], [60], geometria, 15));
        // Parallel 50 m away: not within tolerance.
        Assert.False(CruceRestricciones.Cruza([(-17.78045, -63.18), (-17.78045, -63.178)], [60], geometria, 15));
        // Only touching node 50 (where 60 starts) on the way along 61.
        Assert.False(CruceRestricciones.Cruza([(-17.781, -63.179), (-17.78, -63.18)], [60], geometria, 15));
        // Crossing the interior of 60 perpendicularly (at 90 deg) MUST count as crossed.
        Assert.True(CruceRestricciones.Cruza([(-17.7803, -63.179), (-17.7797, -63.179)], [60], geometria, 15));
        // Entering along 60 near its start (within 10 m of node 50) MUST count as crossed.
        Assert.True(CruceRestricciones.Cruza([(-17.78, -63.18), (-17.78, -63.1799)], [60], geometria, 15));
        // Unknown segments are ignored.
        Assert.False(CruceRestricciones.Cruza([(-17.78, -63.18), (-17.78, -63.178)], [999], geometria, 15));
    }

    // ---- Corrida con datos reales (V20): solo si ALERTA_SMOKE_GRAPH apunta al grafo de Santa Cruz ----

    [Fact]
    public async Task Real_santa_cruz_graph_routes_plaza_to_plan_3000_through_pinvoke_V20()
    {
        var path = Environment.GetEnvironmentVariable("ALERTA_SMOKE_GRAPH");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            output.WriteLine("ALERTA_SMOKE_GRAPH no está definida: se omite la corrida con datos reales.");
            return;
        }
        var bytes = await File.ReadAllBytesAsync(path);
        var fuente = new FakeArchivoGrafo
        {
            Actual = new ArchivoGrafoVigente(1, 1, 1, "real", Path.GetFileName(path), bytes.LongLength, Convert.ToHexStringLower(SHA256.HashData(bytes)), DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow)
        };
        var load = Stopwatch.StartNew();
        var servicio = new GrafoVigenteService(fuente, new InMemoryRestricciones(), new RuteoOptions { DirectorioGrafo = Path.GetDirectoryName(path) }, TimeProvider.System, NullLogger<GrafoVigenteService>.Instance);
        Assert.Equal(ResultadoRecarga.Cargado, await servicio.RecargarAsync());
        load.Stop();
        var grafo = servicio.Estado!.Grafo;
        var plaza = new Coord(-177_834_000, -631_821_000);
        var plan3000 = new Coord(-178_320_000, -631_260_000);
        using var sinRestricciones = grafo.Grafo.Restrictions([], DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        var first = Stopwatch.StartNew();
        var ruta = grafo.Grafo.RoutePoints(plaza, plan3000, 25_000, RoutingAlgorithm.AStar, sinRestricciones);
        first.Stop();
        Assert.Equal(RouteStatus.Ok, ruta.Status);
        var tiempos = new List<double>();
        for (var i = 0; i < 20; i++)
        {
            var sw = Stopwatch.StartNew();
            grafo.Grafo.RoutePoints(plaza, plan3000, 25_000, RoutingAlgorithm.AStar, sinRestricciones);
            sw.Stop();
            tiempos.Add(sw.Elapsed.TotalMilliseconds);
        }
        var dijkstra = Stopwatch.StartNew();
        grafo.Grafo.RoutePoints(plaza, plan3000, 25_000, RoutingAlgorithm.Dijkstra, sinRestricciones);
        dijkstra.Stop();
        tiempos.Sort();
        var info = grafo.Grafo.Info;
        output.WriteLine($"V20 grafo real: nodos={info.NodeCount} aristas={info.EdgeCount} tramos={grafo.Geometria.Count} bytes={bytes.Length} fechaOsm={DateTimeOffset.FromUnixTimeSeconds(info.OsmSnapshotUnix):o}");
        output.WriteLine($"V20 carga (SHA-256 + P/Invoke load + geometría): {load.Elapsed.TotalMilliseconds:F1} ms");
        output.WriteLine($"V20 Plaza → Plan 3000 (A*): primera {first.Elapsed.TotalMilliseconds:F2} ms; mediana de 20 {tiempos[10]:F2} ms; mín {tiempos[0]:F2} ms; máx {tiempos[^1]:F2} ms; Dijkstra {dijkstra.Elapsed.TotalMilliseconds:F2} ms");
        output.WriteLine($"V20 ruta: {ruta.Route!.LengthCm / 100.0:F0} m, {ruta.Route.CostMs / 1000.0:F0} s, {ruta.Route.Geometry.Count} vértices, {ruta.Route.Segments.Count} tramos");
    }
}
