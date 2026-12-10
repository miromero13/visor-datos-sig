using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Records each batch and names the points with a fixed rule (SQL runs in CI: <see cref="SqlSalaRepositoryTests"/>).</summary>
internal sealed class FakeBarrios : IBarrioOsmRepository
{
    public List<(ArchivoGrafoVigente Archivo, (double Lat, double Lon)[] Puntos)> Consultas { get; } = [];
    public Func<double, double, string?> Nombre { get; init; } = (_, _) => "Equipetrol";
    public Exception? Falla { get; init; }

    public Task<IReadOnlyList<string?>> LeerAsync(ArchivoGrafoVigente archivo, IReadOnlyList<(double Lat, double Lon)> puntos, CancellationToken cancellationToken)
    {
        Consultas.Add((archivo, puntos.ToArray()));
        if (Falla is not null) throw Falla;
        return Task.FromResult<IReadOnlyList<string?>>(puntos.Select(p => Nombre(p.Lat, p.Lon)).ToList());
    }
}

internal sealed class FakeMetadatosBarrio(Dictionary<long, TramoMetadatos> filas) : ITramoMetadatosRepository
{
    public List<long[]> Consultas { get; } = [];

    public Task<IReadOnlyDictionary<long, TramoMetadatos>> LeerAsync(ArchivoGrafoVigente archivo, IReadOnlyList<long> ids, CancellationToken cancellationToken)
    {
        Consultas.Add(ids.ToArray());
        return Task.FromResult<IReadOnlyDictionary<long, TramoMetadatos>>(ids.Where(filas.ContainsKey).ToDictionary(id => id, id => filas[id]));
    }
}

/// <summary>T64 / Sala fase 11 (D5): OSM neighbourhood of segments and reports, from the graph snapshot.</summary>
public sealed class BarriosOsmTests
{
    private static FakeMetadatosBarrio Metadatos(string? nombre60 = "Avenida Ñuflo de Chávez") => new(new Dictionary<long, TramoMetadatos>
    {
        [60] = new(nombre60, "primary", 212.5, null, null, "Equipetrol"),
        [61] = new("Calle Sucre", "primary", 120, null, null, null),
        [62] = new("Calle Junín", "residential", 77, null, null, null)
    });

    [Fact]
    public void The_maximum_distance_is_1500_m_and_the_prefilter_never_drops_a_place_in_range()
    {
        Assert.Equal(1500, BarriosOsm.MaxDistanciaM);
        // Planar degrees between points within 1500 m, up to 60° of latitude.
        Assert.True(BarriosOsm.PrefiltroGrados >= 1500 / (110_574 * Math.Cos(Math.PI / 3)));
    }

    [Fact]
    public async Task Segments_by_id_and_by_area_carry_the_neighbourhood_or_null()
    {
        var repositorio = Metadatos();
        await using var host = await RuteoHost.StartAsync(extraServices: s => s.AddSingleton<ITramoMetadatosRepository>(repositorio));
        var validador = await host.ConRoles(RolesAlerta.Validador);

        var porId = (await RuteoHost.Data(await host.Host.Send(HttpMethod.Get, "/api/tramos?ids=60,61", validador))).GetProperty("features").EnumerateArray().ToArray();
        var area = (await RuteoHost.Data(await host.Host.Send(HttpMethod.Get, "/api/tramos/area?bbox=-63.181,-17.782,-63.177,-17.779", validador))).GetProperty("features").EnumerateArray().ToArray();

        foreach (var features in new[] { porId, area })
        {
            Assert.Equal("Equipetrol", features[0].GetProperty("properties").GetProperty("barrio").GetString());
            Assert.Equal(JsonValueKind.Null, features[1].GetProperty("properties").GetProperty("barrio").ValueKind);
        }
    }

    [Fact]
    public async Task Without_a_load_every_segment_neighbourhood_is_null()
    {
        await using var host = await RuteoHost.StartAsync();
        var validador = await host.ConRoles(RolesAlerta.Validador);
        var feature = Assert.Single((await RuteoHost.Data(await host.Host.Send(HttpMethod.Get, "/api/tramos?ids=60", validador))).GetProperty("features").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, feature.GetProperty("properties").GetProperty("barrio").ValueKind);
    }

    [Fact]
    public async Task The_street_search_carries_the_neighbourhood()
    {
        var busqueda = new FakeTramoBusqueda();
        busqueda.Filas.Add(new TramoEncontrado(60, "Avenida Ñuflo de Chávez", "primary", 212.5, 12.34, null, null, "Equipetrol"));
        busqueda.Filas.Add(new TramoEncontrado(61, "Avenida Ñuflo de Chávez", "primary", 120, 80, null, null));
        await using var host = await IncidentesHost.StartAsync(extra: (s, _) => s.AddSingleton<ITramoBusquedaRepository>(busqueda));
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);

        var items = (await IncidentesHost.Data(await host.Get(validador, "/api/tramos/buscar?q=nuflo"))).GetProperty("items").EnumerateArray().ToArray();

        Assert.Equal("Equipetrol", items[0].GetProperty("barrio").GetString());
        Assert.Equal(JsonValueKind.Null, items[1].GetProperty("barrio").ValueKind);
    }

    private static async Task<(IncidentesHost Host, FakeBarrios Barrios, FakeMetadatosBarrio Metadatos)> StartAsync(
        FakeBarrios? barrios = null, FakeMetadatosBarrio? metadatos = null, string? grafo = "dos_caminos")
    {
        barrios ??= new FakeBarrios();
        metadatos ??= Metadatos();
        var host = await IncidentesHost.StartAsync(grafo: grafo, extra: (s, _) =>
        {
            s.AddSingleton<IBarrioOsmRepository>(barrios);
            s.AddSingleton<ITramoMetadatosRepository>(metadatos);
        });
        // Penalizacion with a radius: the three segments are suggested; 60 is the nearest to SobreTramo60.
        host.Incidentes.Tipos[2] = host.Incidentes.Tipos[2] with { RadioPenalizacionM = 500 };
        return (host, barrios, metadatos);
    }

    [Fact]
    public async Task The_detail_names_the_nearest_suggested_street_and_the_neighbourhood_of_the_report()
    {
        var (host, barrios, _) = await StartAsync();
        await using var _h = host;
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var id = await host.ReportarOk(ciudadano, 2, IncidentesHost.SobreTramo60);

        var data = await IncidentesHost.Data(await host.Get(validador, $"/api/incidentes/{id}"));

        Assert.Equal([60L, 61L, 62L], data.GetProperty("tramosSugeridos").EnumerateArray().Select(t => t.GetInt64()));
        Assert.Equal("Avenida Ñuflo de Chávez", data.GetProperty("calle").GetString());
        Assert.Equal("Equipetrol", data.GetProperty("barrio").GetString());
        var consulta = Assert.Single(barrios.Consultas);
        Assert.Equal(Fixtures.Archivo("dos_caminos"), consulta.Archivo);
        Assert.Equal([IncidentesHost.SobreTramo60], consulta.Puntos);
    }

    [Fact]
    public async Task An_unnamed_nearest_street_is_null_instead_of_another_name()
    {
        var (host, _, _) = await StartAsync(metadatos: Metadatos(nombre60: null));
        await using var _h = host;
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var id = await host.ReportarOk(ciudadano, 2, IncidentesHost.SobreTramo60);

        var data = await IncidentesHost.Data(await host.Get(validador, $"/api/incidentes/{id}"));

        Assert.Equal(JsonValueKind.Null, data.GetProperty("calle").ValueKind);
    }

    [Fact]
    public async Task Without_suggestions_there_is_no_street_but_the_neighbourhood_is_still_read()
    {
        var (host, barrios, _) = await StartAsync(barrios: new FakeBarrios { Nombre = (_, _) => null });
        await using var _h = host;
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var bache = await host.ReportarOk(ciudadano, 6, IncidentesHost.SobreTramo60);

        var data = await IncidentesHost.Data(await host.Get(validador, $"/api/incidentes/{bache}"));

        Assert.Equal(JsonValueKind.Null, data.GetProperty("calle").ValueKind);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("barrio").ValueKind);
        Assert.Single(barrios.Consultas);
    }

    [Fact]
    public async Task Without_a_graph_the_detail_has_null_street_and_neighbourhood_and_reads_nothing()
    {
        var (host, barrios, _) = await StartAsync(grafo: null);
        await using var _h = host;
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var incidente = new Incidente(Guid.NewGuid(), "AC-00000-00001", 2, EstadosIncidente.Pendiente, -17.7801, -63.179, null, null, null, null,
            OrigenesIncidente.Ciudadano, null, null, host.Reloj.GetUtcNow());
        host.Incidentes.Filas[incidente.IdIncidente] = incidente;

        var response = await host.Get(validador, $"/api/incidentes/{incidente.IdIncidente}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await IncidentesHost.Data(response);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("calle").ValueKind);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("barrio").ValueKind);
        Assert.Empty(barrios.Consultas);
    }

    [Fact]
    public async Task A_neighbourhood_outage_keeps_the_detail_and_the_inbox_with_null()
    {
        var (host, barrios, _) = await StartAsync(barrios: new FakeBarrios { Falla = new InvalidOperationException("dato privado de prueba") });
        await using var _h = host;
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var id = await host.ReportarOk(ciudadano, 2, IncidentesHost.SobreTramo60);

        var detalle = await host.Get(validador, $"/api/incidentes/{id}");
        var bandeja = await host.Get(validador, "/api/incidentes");

        Assert.Equal(HttpStatusCode.OK, detalle.StatusCode);
        var data = await IncidentesHost.Data(detalle);
        Assert.Equal("Avenida Ñuflo de Chávez", data.GetProperty("calle").GetString());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("barrio").ValueKind);
        Assert.Equal(HttpStatusCode.OK, bandeja.StatusCode);
        var item = Assert.Single((await IncidentesHost.Data(bandeja)).GetProperty("items").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("barrio").ValueKind);
    }

    [Fact]
    public async Task The_inbox_reads_every_neighbourhood_in_one_batch_and_keeps_the_previous_fields()
    {
        (double Lat, double Lon) otro = (-17.79, -63.19);
        var (host, barrios, _) = await StartAsync(barrios: new FakeBarrios { Nombre = (lat, _) => lat > -17.785 ? "Equipetrol" : null });
        await using var _h = host;
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var primero = await host.ReportarOk(ciudadano, 6, IncidentesHost.SobreTramo60);
        host.Reloj.Now = host.Reloj.Now.AddMinutes(1);
        var segundo = await host.ReportarOk(ciudadano, 6, otro);
        var detalle = (await IncidentesHost.Data(await host.Get(validador, $"/api/incidentes/{primero}"))).GetProperty("incidente");
        barrios.Consultas.Clear();

        var response = await host.Get(validador, "/api/incidentes");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await IncidentesHost.Data(response)).GetProperty("items").EnumerateArray().ToDictionary(i => Guid.Parse(i.GetProperty("id").GetString()!));
        Assert.Equal("Equipetrol", items[primero].GetProperty("barrio").GetString());
        Assert.Equal(JsonValueKind.Null, items[segundo].GetProperty("barrio").ValueKind);
        var consulta = Assert.Single(barrios.Consultas);
        Assert.Equal(Fixtures.Archivo("dos_caminos"), consulta.Archivo);
        Assert.Equal(2, consulta.Puntos.Length);
        // Additive: the item is the previous team DTO plus barrio.
        Assert.Equal(detalle.EnumerateObject().Select(p => p.Name).Append("barrio").Order(), items[primero].EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(detalle.GetProperty("fechaReporte").GetString(), items[primero].GetProperty("fechaReporte").GetString());
    }

    [Fact]
    public async Task Without_a_graph_the_inbox_has_null_neighbourhoods_and_reads_nothing()
    {
        var (host, barrios, _) = await StartAsync(grafo: null);
        await using var _h = host;
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        await host.ReportarOk(ciudadano, 6, IncidentesHost.SobreTramo60);

        var item = Assert.Single((await IncidentesHost.Data(await host.Get(validador, "/api/incidentes"))).GetProperty("items").EnumerateArray());

        Assert.Equal(JsonValueKind.Null, item.GetProperty("barrio").ValueKind);
        Assert.Empty(barrios.Consultas);
    }
}
