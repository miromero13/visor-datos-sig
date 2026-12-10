using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AlertaCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Segment geometry of the loaded graph snapshot (T12c): <c>GET /api/tramos?ids=</c>, <c>?geometria=1</c> on
/// <c>GET /api/restricciones/vigentes</c> and the suggested segments of the incident detail, over the fixture graphs.
/// </summary>
public sealed class TramosGeometriaTests
{
    private static double[][] Coordenadas(JsonElement geometria)
    {
        Assert.Equal("LineString", geometria.GetProperty("type").GetString());
        return geometria.GetProperty("coordinates").EnumerateArray().Select(c => c.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray();
    }

    [Fact]
    public async Task Segments_come_as_GeoJSON_LineStrings_of_the_loaded_snapshot_in_the_requested_order()
    {
        await using var host = await RuteoHost.StartAsync();
        var cuadrilla = await host.ConRoles(RolesAlerta.Cuadrilla);

        var response = await host.Host.Send(HttpMethod.Get, "/api/tramos?ids=62,60,999,60", cuadrilla);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await RuteoHost.Data(response);
        Assert.Equal(("FeatureCollection", 10), (data.GetProperty("type").GetString(), data.GetProperty("idInstantanea").GetInt32()));
        var features = data.GetProperty("features").EnumerateArray().ToArray();
        Assert.Equal([62L, 60L], features.Select(f => f.GetProperty("id").GetInt64()));
        Assert.All(features, f => Assert.Equal(("Feature", f.GetProperty("id").GetInt64()), (f.GetProperty("type").GetString(), f.GetProperty("properties").GetProperty("idTramo").GetInt64())));
        Assert.Equal([[-63.18, -17.78], [-63.178, -17.78]], Coordenadas(features[1].GetProperty("geometry")));
        Assert.Equal([[-63.178, -17.78], [-63.179, -17.781]], Coordenadas(features[0].GetProperty("geometry")));
        Assert.Equal([999L], data.GetProperty("desconocidos").EnumerateArray().Select(d => d.GetInt64()));
        Assert.All(features, SinMetadatos);
    }

    private static void SinMetadatos(JsonElement feature)
    {
        var properties = feature.GetProperty("properties");
        foreach (var campo in new[] { "nombre", "clase", "longitudM", "indiceSusceptibilidad", "nivelSusceptibilidad", "barrio" })
            Assert.Equal(JsonValueKind.Null, properties.GetProperty(campo).ValueKind);
    }

    [Theory]
    [InlineData("-63.181,-17.782,-63.177,-17.779", new long[] { 60, 61, 62 })]
    [InlineData("-63.1792,-17.78,-63.1788,-17.7799", new long[] { 60 })] // crosses the window with both endpoints outside; touches its bottom edge
    [InlineData("-63.17999,-17.78099,-63.1799,-17.7809", new long[0])] // overlaps 61's extent but not its line
    [InlineData("0,0,0.05,0.05", new long[0])]
    public async Task Area_returns_complete_sorted_unclipped_features_from_the_loaded_graph(string bbox, long[] ids)
    {
        await using var host = await RuteoHost.StartAsync(settings: new Dictionary<string, string?> { ["Ruteo:MaxTramosPorConsulta"] = "3" });
        var validador = await host.ConRoles(RolesAlerta.Validador);
        var response = await host.Host.Send(HttpMethod.Get, "/api/tramos/area?bbox=" + bbox, validador);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var data = body.GetProperty("data");
        Assert.Equal(("FeatureCollection", 10, 1), (data.GetProperty("type").GetString(), data.GetProperty("idInstantanea").GetInt32(), data.GetProperty("idArchivoGrafo").GetInt32()));
        Assert.True(body.GetProperty("meta").GetProperty("completo").GetBoolean());
        var features = data.GetProperty("features").EnumerateArray().ToArray();
        Assert.Equal(ids, features.Select(f => f.GetProperty("id").GetInt64()));
        Assert.All(features, SinMetadatos);
        if (features.Length != 0)
        {
            Assert.Equal(60L, features[0].GetProperty("properties").GetProperty("idTramo").GetInt64());
            Assert.Equal([[-63.18, -17.78], [-63.178, -17.78]], Coordenadas(features[0].GetProperty("geometry")));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("?bbox=")]
    [InlineData("?bbox=0,0,0.01")]
    [InlineData("?bbox=0,0,NaN,0.01")]
    [InlineData("?bbox=0,0,0.01,Infinity")]
    [InlineData("?bbox=180,0,180.01,0.01")]
    [InlineData("?bbox=0,-90.01,0.01,-90")]
    [InlineData("?bbox=0.01,0,0,0.01")]
    [InlineData("?bbox=0,0,0.01,0")]
    [InlineData("?bbox=0,0,0.05001,0.01")]
    [InlineData("?bbox=0,0,0.01,0.05001")]
    [InlineData("?bbox=0,0,0.01,0.01&bbox=0,0,0.01,0.01")]
    public async Task Area_rejects_invalid_or_oversized_windows(string query)
    {
        await using var host = await RuteoHost.StartAsync();
        var validador = await host.ConRoles(RolesAlerta.Validador);
        var response = await host.Host.Send(HttpMethod.Get, "/api/tramos/area" + query, validador);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Indicá un bbox en grados WGS 84 (minLon,minLat,maxLon,maxLat), de hasta 0.05° por lado.", await AlertaHost.Detail(response));
    }

    [Fact]
    public async Task Area_rejects_overflow_instead_of_returning_a_partial_collection()
    {
        var repositorio = new Metadatos();
        await using var host = await RuteoHost.StartAsync(settings: new Dictionary<string, string?> { ["Ruteo:MaxTramosPorConsulta"] = "2" },
            extraServices: s => s.AddSingleton<ITramoMetadatosRepository>(repositorio));
        var validador = await host.ConRoles(RolesAlerta.Validador);
        var response = await host.Host.Send(HttpMethod.Get, "/api/tramos/area?bbox=-63.181,-17.782,-63.177,-17.779", validador);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("El área supera el límite de consulta. Reducí el bbox y volvé a intentar.", body.GetProperty("detail").GetString());
        Assert.False(body.TryGetProperty("data", out _));
        Assert.Empty(repositorio.Consultas);
    }

    [Fact]
    public async Task Area_requires_an_operator_and_returns_503_without_a_graph()
    {
        const string path = "/api/tramos/area?bbox=-63.181,-17.782,-63.177,-17.779";
        await using var host = await RuteoHost.StartAsync(grafo: null);
        var ciudadano = await host.Ciudadano();
        var cuadrilla = await host.ConRoles(RolesAlerta.Cuadrilla);
        var admin = await host.ConRoles(RolesAlerta.Administrador);
        var validador = await host.ConRoles(RolesAlerta.Validador);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Get, path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Get, path, ciudadano)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Get, path, cuadrilla)).StatusCode);
        foreach (var operador in new[] { admin, validador })
        {
            var response = await host.Host.Send(HttpMethod.Get, path, operador);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal(RuteoEndpoints.SinGrafo, await AlertaHost.Detail(response));
        }
    }

    [Fact]
    public async Task A_segment_with_intermediate_vertices_keeps_them()
    {
        await using var host = await RuteoHost.StartAsync("geometria");
        var validador = await host.ConRoles(RolesAlerta.Validador);

        var data = await RuteoHost.Data(await host.Host.Send(HttpMethod.Get, "/api/tramos?ids=8", validador));

        var feature = Assert.Single(data.GetProperty("features").EnumerateArray());
        Assert.Equal([[-63.176, -17.78], [-63.1758, -17.781], [-63.176, -17.782]], Coordenadas(feature.GetProperty("geometry")));
        Assert.Empty(data.GetProperty("desconocidos").EnumerateArray());
    }

    [Theory]
    [InlineData("/api/tramos")]
    [InlineData("/api/tramos?ids=")]
    [InlineData("/api/tramos?ids=60,abc")]
    [InlineData("/api/tramos?ids=60,,62")]
    public async Task Missing_or_invalid_ids_are_rejected(string path)
    {
        await using var host = await RuteoHost.StartAsync();
        var validador = await host.ConRoles(RolesAlerta.Validador);

        var response = await host.Host.Send(HttpMethod.Get, path, validador);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Indicá los tramos con ids=<IdTramo>,<IdTramo>,… (números enteros).", await AlertaHost.Detail(response));
    }

    [Fact]
    public async Task The_maximum_number_of_ids_comes_from_configuration()
    {
        await using var host = await RuteoHost.StartAsync(settings: new Dictionary<string, string?> { ["Ruteo:MaxTramosPorConsulta"] = "2" });
        var validador = await host.ConRoles(RolesAlerta.Validador);

        var muchos = await host.Host.Send(HttpMethod.Get, "/api/tramos?ids=60,61,62", validador);
        var justos = await host.Host.Send(HttpMethod.Get, "/api/tramos?ids=60,61,61", validador);

        Assert.Equal(HttpStatusCode.BadRequest, muchos.StatusCode);
        Assert.Equal("Pedí hasta 2 tramos por consulta.", await AlertaHost.Detail(muchos));
        Assert.Equal(HttpStatusCode.OK, justos.StatusCode);
        Assert.Equal(200, RuteoOptions.From(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()).MaxTramosPorConsulta);
    }

    [Fact]
    public async Task Only_the_team_reads_segments_and_without_a_graph_it_is_503()
    {
        await using var host = await RuteoHost.StartAsync();
        var ciudadano = await host.Ciudadano();
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Get, "/api/tramos?ids=60", ciudadano)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Get, "/api/tramos?ids=60")).StatusCode);

        await using var sinGrafo = await RuteoHost.StartAsync(grafo: null);
        var response = await sinGrafo.Host.Send(HttpMethod.Get, "/api/tramos?ids=60", await sinGrafo.ConRoles(RolesAlerta.Validador));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(RuteoEndpoints.SinGrafo, await AlertaHost.Detail(response));
    }

    [Fact]
    public async Task Current_restrictions_carry_their_segment_geometry_only_when_asked()
    {
        var ahora = DateTimeOffset.UtcNow;
        await using var host = await RuteoHost.StartAsync(seed: r => r.Add(10, 60, RestrictionKind.Bloqueo, ahora.AddHours(-1), ahora.AddHours(5)));
        var validador = await host.ConRoles(RolesAlerta.Validador);

        var con = (await RuteoHost.Data(await host.Host.Send(HttpMethod.Get, "/api/restricciones/vigentes?geometria=1", validador))).GetProperty("restricciones");
        var sin = (await RuteoHost.Data(await host.Host.Send(HttpMethod.Get, "/api/restricciones/vigentes", validador))).GetProperty("restricciones");
        var cero = (await RuteoHost.Data(await host.Host.Send(HttpMethod.Get, "/api/restricciones/vigentes?geometria=0", validador))).GetProperty("restricciones");
        var invalida = await host.Host.Send(HttpMethod.Get, "/api/restricciones/vigentes?geometria=si", validador);

        var item = Assert.Single(con.EnumerateArray());
        Assert.Equal(60L, item.GetProperty("idTramo").GetInt64());
        Assert.Equal([[-63.18, -17.78], [-63.178, -17.78]], Coordenadas(item.GetProperty("geometria")));
        // Without the option the shape is the previous one.
        Assert.Equal(["desde", "factor", "hasta", "idTramo", "tipo"], Assert.Single(sin.EnumerateArray()).EnumerateObject().Select(p => p.Name).Order());
        Assert.False(Assert.Single(cero.EnumerateArray()).TryGetProperty("geometria", out _));
        Assert.Equal(HttpStatusCode.BadRequest, invalida.StatusCode);
        Assert.Equal("geometria debe ser 1 (con la geometría de cada tramo) o 0.", await AlertaHost.Detail(invalida));
    }

    private sealed class Metadatos : ITramoMetadatosRepository
    {
        public List<(ArchivoGrafoVigente Grafo, long[] Ids)> Consultas { get; } = [];
        public Func<CancellationToken, Task>? AntesDeResponder { get; init; }

        public async Task<IReadOnlyDictionary<long, TramoMetadatos>> LeerAsync(ArchivoGrafoVigente archivo, IReadOnlyList<long> ids, CancellationToken cancellationToken)
        {
            Consultas.Add((archivo, ids.ToArray()));
            if (AntesDeResponder is not null) await AntesDeResponder(cancellationToken);
            return archivo.IdInstantanea switch
            {
                10 => new Dictionary<long, TramoMetadatos>
                {
                    [60] = new("Avenida Ñuflo de Chávez", "primary", 212.5, 0.8123m, "Muy alta"),
                    [62] = new(null, "residential", 77, null, null)
                },
                _ => new Dictionary<long, TramoMetadatos> { [60] = new("Otro extracto", "primary", 10, null, null) }
            };
        }
    }

    private static void Tramo60Enriquecido(JsonElement feature)
    {
        var p = feature.GetProperty("properties");
        Assert.Equal(60L, p.GetProperty("idTramo").GetInt64());
        Assert.Equal("Avenida Ñuflo de Chávez", p.GetProperty("nombre").GetString());
        Assert.Equal("primary", p.GetProperty("clase").GetString());
        Assert.Equal(212.5, p.GetProperty("longitudM").GetDouble());
        Assert.Equal(0.8123m, p.GetProperty("indiceSusceptibilidad").GetDecimal());
        Assert.Equal("alta", p.GetProperty("nivelSusceptibilidad").GetString());
    }

    [Fact]
    public async Task By_id_enriches_only_known_segments_in_one_batch_without_inventing_names()
    {
        var repositorio = new Metadatos();
        await using var host = await RuteoHost.StartAsync(extraServices: s => s.AddSingleton<ITramoMetadatosRepository>(repositorio));
        var cuadrilla = await host.ConRoles(RolesAlerta.Cuadrilla);
        var response = await host.Host.Send(HttpMethod.Get, "/api/tramos?ids=62,999,60,62", cuadrilla);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(body.GetProperty("meta").EnumerateObject());
        var features = body.GetProperty("data").GetProperty("features").EnumerateArray().ToArray();
        Tramo60Enriquecido(features[1]);
        var sinNombre = features[0].GetProperty("properties");
        Assert.Equal(JsonValueKind.Null, sinNombre.GetProperty("nombre").ValueKind);
        Assert.Equal("residential", sinNombre.GetProperty("clase").GetString());
        Assert.Equal(77, sinNombre.GetProperty("longitudM").GetDouble());
        Assert.Equal(JsonValueKind.Null, sinNombre.GetProperty("indiceSusceptibilidad").ValueKind);
        Assert.Equal(JsonValueKind.Null, sinNombre.GetProperty("nivelSusceptibilidad").ValueKind);
        var consulta = Assert.Single(repositorio.Consultas);
        Assert.Equal(Fixtures.Archivo("dos_caminos"), consulta.Grafo);
        Assert.Equal([62L, 60L], consulta.Ids);
    }

    [Fact]
    public async Task Area_keeps_its_graph_and_batch_when_the_graph_reloads_during_the_read()
    {
        const string path = "/api/tramos/area?bbox=-63.181,-17.782,-63.177,-17.779";
        var consultaIniciada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var continuar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var repositorio = new Metadatos { AntesDeResponder = ct => { consultaIniciada.SetResult(); return continuar.Task.WaitAsync(ct); } };
        await using var host = await RuteoHost.StartAsync(extraServices: s => s.AddSingleton<ITramoMetadatosRepository>(repositorio));
        var operador = await host.ConRoles(RolesAlerta.Administrador);
        var response = host.Host.Send(HttpMethod.Get, path, operador);
        try
        {
            await consultaIniciada.Task.WaitAsync(TimeSpan.FromSeconds(5));
            host.Fuente.Actual = Fixtures.Archivo("geometria", id: 2, idInstantanea: 11);
            Assert.Equal(ResultadoRecarga.Cargado, await host.Grafos.RecargarAsync());
        }
        finally { continuar.SetResult(); }

        var result = await response;
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var data = await RuteoHost.Data(result);
        Assert.Equal((10, 1), (data.GetProperty("idInstantanea").GetInt32(), data.GetProperty("idArchivoGrafo").GetInt32()));
        var features = data.GetProperty("features").EnumerateArray().ToArray();
        Assert.Equal([60L, 61L, 62L], features.Select(f => f.GetProperty("id").GetInt64()));
        Tramo60Enriquecido(features[0]);
        Assert.Equal([[-63.18, -17.78], [-63.178, -17.78]], Coordenadas(features[0].GetProperty("geometry")));
        var consulta = Assert.Single(repositorio.Consultas);
        Assert.Equal(Fixtures.Archivo("dos_caminos"), consulta.Grafo);
        Assert.Equal([60L, 61L, 62L], consulta.Ids);
    }

    [Fact]
    public async Task Aborting_an_area_request_cancels_the_pending_batch()
    {
        var consultaIniciada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var repositorio = new Metadatos
        {
            AntesDeResponder = async ct =>
            {
                consultaIniciada.SetResult();
                try { await Task.Delay(TimeSpan.FromSeconds(10), ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { cancelada.SetResult(); throw; }
            }
        };
        await using var host = await RuteoHost.StartAsync(extraServices: s => s.AddSingleton<ITramoMetadatosRepository>(repositorio));
        using var clienteCancelado = new CancellationTokenSource();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/tramos/area?bbox=-63.181,-17.782,-63.177,-17.779");
        request.Headers.Authorization = new("Bearer", await host.ConRoles(RolesAlerta.Validador));
        var response = host.Host.Client.SendAsync(request, clienteCancelado.Token);

        await consultaIniciada.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await clienteCancelado.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await response);
        await cancelada.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_metadata_outage_is_explicit_for_area_but_preserves_legacy_geometry()
    {
        var repositorio = new Metadatos { AntesDeResponder = _ => throw new InvalidOperationException("dato privado de prueba") };
        await using var host = await RuteoHost.StartAsync(extraServices: s => s.AddSingleton<ITramoMetadatosRepository>(repositorio));
        var operador = await host.ConRoles(RolesAlerta.Validador);
        var area = await host.Host.Send(HttpMethod.Get, "/api/tramos/area?bbox=-63.181,-17.782,-63.177,-17.779", operador);
        var porId = await host.Host.Send(HttpMethod.Get, "/api/tramos?ids=60", operador);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, area.StatusCode);
        Assert.Equal("No se pudieron consultar los datos de los tramos del área. Volvé a intentar en unos minutos.", await AlertaHost.Detail(area));
        Assert.Equal(HttpStatusCode.OK, porId.StatusCode);
        SinMetadatos(Assert.Single((await RuteoHost.Data(porId)).GetProperty("features").EnumerateArray()));
    }

    [Fact]
    public async Task The_incident_detail_adds_the_geometry_of_its_suggested_segments()
    {
        var repositorio = new Metadatos();
        await using var host = await IncidentesHost.StartAsync(extra: (s, _) => s.AddSingleton<ITramoMetadatosRepository>(repositorio));
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var anegada = await host.ReportarOk(ciudadano, 1, IncidentesHost.SobreTramo60);
        var bache = await host.ReportarOk(ciudadano, 6, IncidentesHost.SobreTramo60);

        var detalle = await IncidentesHost.Data(await host.Get(validador, $"/api/incidentes/{anegada}"));
        var sinTramos = await IncidentesHost.Data(await host.Get(validador, $"/api/incidentes/{bache}"));

        Assert.Equal([60L], detalle.GetProperty("tramosSugeridos").EnumerateArray().Select(t => t.GetInt64()));
        var geometria = detalle.GetProperty("tramosSugeridosGeometria");
        Assert.Equal("FeatureCollection", geometria.GetProperty("type").GetString());
        var feature = Assert.Single(geometria.GetProperty("features").EnumerateArray());
        Assert.Equal(60L, feature.GetProperty("id").GetInt64());
        Assert.Equal([[-63.18, -17.78], [-63.178, -17.78]], Coordenadas(feature.GetProperty("geometry")));
        Tramo60Enriquecido(feature);
        Assert.Empty(sinTramos.GetProperty("tramosSugeridos").EnumerateArray());
        Assert.Empty(sinTramos.GetProperty("tramosSugeridosGeometria").GetProperty("features").EnumerateArray());
        var consulta = Assert.Single(repositorio.Consultas);
        Assert.Equal(Fixtures.Archivo("dos_caminos"), consulta.Grafo);
        Assert.Equal([60L], consulta.Ids);
    }
}
