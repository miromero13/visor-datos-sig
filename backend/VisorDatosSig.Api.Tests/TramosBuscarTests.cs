using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Records the query and answers with fixed rows (SQL search runs in CI: <see cref="SqlSalaRepositoryTests"/>).</summary>
internal sealed class FakeTramoBusqueda : ITramoBusquedaRepository
{
    public List<TramoEncontrado> Filas { get; } = new();
    public List<ConsultaTramos> Consultas { get; } = new();

    public Task<IReadOnlyList<TramoEncontrado>> BuscarAsync(ConsultaTramos consulta, CancellationToken cancellationToken)
    {
        Consultas.Add(consulta);
        return Task.FromResult<IReadOnlyList<TramoEncontrado>>(Filas
            .Where(f => BusquedaTramos.Coincide(f.Nombre, consulta.Palabras))
            .Take(consulta.Limite).ToList());
    }
}

/// <summary>S30 C2: <c>GET /api/tramos/buscar?q=&amp;lat=&amp;lon=&amp;limite=8</c>.</summary>
public sealed class TramosBuscarTests
{
    // ---- Pure rules ----

    [Fact]
    public void Words_are_split_on_spaces_without_accents_or_case_and_all_must_match()
    {
        Assert.Equal(["av", "cristo", "redentor"], BusquedaTramos.Palabras("  Av  CRISTO redentor "));
        Assert.Equal(["nuflo", "chavez"], BusquedaTramos.Palabras("Ñuflo Chávez ñuflo"));
        Assert.True(BusquedaTramos.Coincide("Avenida Ñuflo de Chávez", BusquedaTramos.Palabras("chavez nuflo")));
        Assert.False(BusquedaTramos.Coincide("Avenida Ñuflo de Chávez", BusquedaTramos.Palabras("chavez banzer")));
        Assert.False(BusquedaTramos.Coincide(null, BusquedaTramos.Palabras("chavez")));
    }

    [Fact]
    public void Like_patterns_escape_the_wildcards_of_SQL_Server()
    {
        Assert.Equal("%av%", BusquedaTramos.PatronLike("av"));
        Assert.Equal("%10[%]%", BusquedaTramos.PatronLike("10%"));
        Assert.Equal("%a[_]b%", BusquedaTramos.PatronLike("a_b"));
        Assert.Equal("%[[]x%", BusquedaTramos.PatronLike("[x"));
    }

    [Theory]
    [InlineData("Muy alta", "alta")]
    [InlineData("Alta", "alta")]
    [InlineData("Media", "media")]
    [InlineData("Baja", "baja")]
    [InlineData("Muy baja", "baja")]
    [InlineData(null, null)]
    public void Susceptibility_classes_map_to_three_levels(string? clase, string? nivel) =>
        Assert.Equal(nivel, BusquedaTramos.Nivel(clase));

    [Theory]
    [InlineData(null, 8)]
    [InlineData(1, 1)]
    [InlineData(20, 20)]
    [InlineData(50, 20)]
    [InlineData(0, 1)]
    public void The_limit_defaults_to_8_and_is_at_most_20(int? pedido, int limite) =>
        Assert.Equal(limite, BusquedaTramos.Limite(pedido));

    // ---- Endpoint ----

    private static async Task<(IncidentesHost Host, FakeTramoBusqueda Busqueda)> StartAsync(string? grafo = "dos_caminos")
    {
        var busqueda = new FakeTramoBusqueda();
        var host = await IncidentesHost.StartAsync(grafo: grafo, extra: (s, _) => s.AddSingleton<ITramoBusquedaRepository>(busqueda));
        return (host, busqueda);
    }

    [Fact]
    public async Task It_finds_segments_of_the_loaded_graph_with_geometry_distance_and_susceptibility()
    {
        var (host, busqueda) = await StartAsync();
        await using var _ = host;
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        busqueda.Filas.Add(new TramoEncontrado(60, "Avenida Ñuflo de Chávez", "primary", 212.5, 12.34, 0.8123m, "Muy alta"));
        busqueda.Filas.Add(new TramoEncontrado(61, "Avenida Ñuflo de Chávez", "primary", 120, 80.06, null, null));
        busqueda.Filas.Add(new TramoEncontrado(999, "Avenida Ñuflo de Chávez", "primary", 50, 90, null, null)); // not in the loaded graph
        busqueda.Filas.Add(new TramoEncontrado(62, "Calle Sucre", "residential", 70, 5, null, null));

        var response = await host.Get(validador, "/api/tramos/buscar?q=nuflo%20CHAVEZ&lat=-17.7801&lon=-63.179");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await IncidentesHost.Data(response)).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal([60L, 61L], items.Select(i => i.GetProperty("idTramo").GetInt64()));
        var primero = items[0];
        Assert.Equal("Avenida Ñuflo de Chávez", primero.GetProperty("nombre").GetString());
        Assert.Equal("primary", primero.GetProperty("clase").GetString());
        Assert.Equal(212.5, primero.GetProperty("longitudM").GetDouble());
        Assert.Equal(12.3, primero.GetProperty("distanciaM").GetDouble());
        Assert.Equal("LineString", primero.GetProperty("geometria").GetProperty("type").GetString());
        Assert.True(primero.GetProperty("geometria").GetProperty("coordinates").GetArrayLength() >= 2);
        Assert.Equal("alta", primero.GetProperty("nivelSusceptibilidad").GetString());
        Assert.Equal(0.8123m, primero.GetProperty("indiceSusceptibilidad").GetDecimal());
        Assert.Equal(JsonValueKind.Null, items[1].GetProperty("nivelSusceptibilidad").ValueKind);
        var consulta = Assert.Single(busqueda.Consultas);
        Assert.Equal((10, 8, (double?)-17.7801, (double?)-63.179), (consulta.IdInstantanea, consulta.Limite, consulta.Lat, consulta.Lon));
        Assert.Equal(["nuflo", "chavez"], consulta.Palabras);
    }

    [Fact]
    public async Task Without_a_point_there_is_no_distance_and_the_limit_is_capped_at_20()
    {
        var (host, busqueda) = await StartAsync();
        await using var _ = host;
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        busqueda.Filas.Add(new TramoEncontrado(60, "Calle Sucre", "residential", 70, null, null, null));

        var response = await host.Get(validador, "/api/tramos/buscar?q=su&limite=100");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var item = Assert.Single((await IncidentesHost.Data(response)).GetProperty("items").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("distanciaM").ValueKind);
        var consulta = Assert.Single(busqueda.Consultas);
        Assert.Equal((20, (double?)null, (double?)null), (consulta.Limite, consulta.Lat, consulta.Lon));
    }

    [Theory]
    [InlineData("/api/tramos/buscar", "Escribí al menos 2 letras del nombre de la calle.")]
    [InlineData("/api/tramos/buscar?q=%20a%20", "Escribí al menos 2 letras del nombre de la calle.")]
    [InlineData("/api/tramos/buscar?q=sucre&lat=-17.78", "Indicá lat y lon juntos, en grados (WGS 84).")]
    [InlineData("/api/tramos/buscar?q=sucre&lat=-97&lon=-63.1", "Indicá lat y lon juntos, en grados (WGS 84).")]
    [InlineData("/api/tramos/buscar?q=sucre&lat=x&lon=-63.1", "Indicá lat y lon juntos, en grados (WGS 84).")]
    public async Task Invalid_queries_are_400_and_do_not_search(string path, string detalle)
    {
        var (host, busqueda) = await StartAsync();
        await using var _ = host;
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);

        var response = await host.Get(validador, path);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(detalle, await AlertaHost.Detail(response));
        Assert.Empty(busqueda.Consultas);
    }

    [Fact]
    public async Task Without_a_published_graph_it_is_503()
    {
        var (host, busqueda) = await StartAsync(grafo: null);
        await using var _ = host;
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);

        var response = await host.Get(validador, "/api/tramos/buscar?q=sucre");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(RuteoEndpoints.SinGrafo, await AlertaHost.Detail(response));
        Assert.Empty(busqueda.Consultas);
    }

    [Fact]
    public async Task Only_validators_and_administrators_can_search()
    {
        var (host, _) = await StartAsync();
        await using var __ = host;
        var (ciudadano, _) = await host.Ciudadano();
        var (cuadrilla, _) = await host.ConRoles(RolesAlerta.Cuadrilla);
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Get(null, "/api/tramos/buscar?q=sucre")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(ciudadano, "/api/tramos/buscar?q=sucre")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(cuadrilla, "/api/tramos/buscar?q=sucre")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Get(admin, "/api/tramos/buscar?q=sucre")).StatusCode);
    }
}
