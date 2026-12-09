using System.Net;
using System.Text.Json;
using AlertaCore;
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

    [Fact]
    public async Task The_incident_detail_adds_the_geometry_of_its_suggested_segments()
    {
        await using var host = await IncidentesHost.StartAsync();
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
        Assert.Empty(sinTramos.GetProperty("tramosSugeridos").EnumerateArray());
        Assert.Empty(sinTramos.GetProperty("tramosSugeridosGeometria").GetProperty("features").EnumerateArray());
    }
}
