using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using AlertaCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace VisorDatosSig.Api.Tests;

/// <summary>In-memory dbo.Servicios (only what the API reads: Hospital and Bomberos with fuente and fecha).</summary>
internal sealed class InMemoryServicios : IServiciosRepository
{
    public List<ServicioEmergencia> Filas { get; } = new();
    public int Lecturas;

    public Task<IReadOnlyList<ServicioEmergencia>> ListarAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Lecturas);
        return Task.FromResult<IReadOnlyList<ServicioEmergencia>>(Filas.ToList());
    }
}

internal sealed class InMemoryHexagonos : IHexagonosRepository
{
    public List<PoblacionHex> Filas { get; } = new();
    public Task<IReadOnlyList<PoblacionHex>> ListarAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PoblacionHex>>(Filas.ToList());
}

internal sealed class InMemorySusceptibilidad : ISusceptibilidadRepository
{
    public List<(int IdInstantanea, SusceptibilidadFila Fila)> Filas { get; } = new();
    public Task<IReadOnlyList<SusceptibilidadFila>> ListarAsync(int idInstantanea, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SusceptibilidadFila>>(Filas.Where(f => f.IdInstantanea == idInstantanea).Select(f => f.Fila).ToList());
}

internal sealed class FakeConteoReportes : IConteoReportesSource
{
    public List<ConteoCelda> Conteos { get; } = new();
    public List<FiltroConcentracion> Filtros { get; } = new();
    public Task<IReadOnlyList<ConteoCelda>> ContarAsync(FiltroConcentracion filtro, CancellationToken cancellationToken)
    {
        Filtros.Add(filtro);
        return Task.FromResult<IReadOnlyList<ConteoCelda>>(Conteos.ToList());
    }
}

/// <summary>In-memory dbo.EscenariosAccesibilidad + dbo.ResultadosAccesibilidad with the semantics of SqlEscenarioRepository.</summary>
internal sealed class InMemoryEscenarios : IEscenarioRepository
{
    private readonly object sync = new();
    private int next = 1;
    public List<EscenarioGuardado> Escenarios { get; } = new();
    public List<(int IdEscenario, string TipoServicio, ResultadoCelda Celda)> Resultados { get; } = new();

    public Task<EscenarioGuardado> GuardarAsync(NuevoEscenario e, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var guardado = new EscenarioGuardado(next++, e.Tipo, e.Nombre, e.Fecha, e.Instante, e.IdArchivoGrafo, e.IdInstantanea, e.SumaGrafo,
                e.SumaServicios, e.MaxAjusteM, e.Tramos, e.Resumen, e.DuracionCalculoMs);
            Escenarios.Add(guardado);
            foreach (var (tipo, celdas) in e.Resultados)
                foreach (var celda in celdas) Resultados.Add((guardado.IdEscenario, tipo, celda));
            return Task.FromResult(guardado);
        }
    }

    public Task<IReadOnlyList<EscenarioGuardado>> ListarAsync(int maximo, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult<IReadOnlyList<EscenarioGuardado>>(Escenarios.OrderByDescending(e => e.IdEscenario).Take(maximo).ToList());
    }

    public Task<EscenarioGuardado?> ObtenerAsync(int idEscenario, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult(Escenarios.FirstOrDefault(e => e.IdEscenario == idEscenario));
    }

    public Task<IReadOnlyList<ResultadoCelda>> ResultadosAsync(int idEscenario, string tipoServicio, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult<IReadOnlyList<ResultadoCelda>>(Resultados
                .Where(r => r.IdEscenario == idEscenario && r.TipoServicio == tipoServicio)
                .Select(r => r.Celda).OrderBy(c => c.IdHex).ToList());
    }
}

/// <summary>An Alerta host with the routing and analysis endpoints over a fixture graph and in-memory storage.</summary>
internal sealed class AnalisisHost : IAsyncDisposable
{
    /// <summary>Points of the grilla fixture (the origin points of its accesibilidad-simulado query).</summary>
    public static readonly (double Lat, double Lon) PuntoA = (-17.7800200, -63.1796000);
    public static readonly (double Lat, double Lon) PuntoB = (-17.7849700, -63.1754000);
    public const string FechaServicios = "2026-12-07T21:21:35+00:00";
    public const string FuenteOsm = "© colaboradores de OpenStreetMap (ODbL), Geofabrik bolivia-latest.osm.pbf";

    public required RuteoHost Ruteo { get; init; }
    public required InMemoryServicios Servicios { get; init; }
    public required InMemoryHexagonos Hexagonos { get; init; }
    public required InMemorySusceptibilidad Susceptibilidad { get; init; }
    public required FakeConteoReportes Conteos { get; init; }
    public required InMemoryEscenarios Escenarios { get; init; }

    public AlertaHost Host => Ruteo.Host;

    public static ServicioEmergencia Servicio(int id, string tipo, (double Lat, double Lon) punto, string? nombre = null) =>
        new(id, tipo, nombre ?? tipo + " " + id, punto.Lat, punto.Lon, FuenteOsm, DateTimeOffset.Parse(FechaServicios, CultureInfo.InvariantCulture), "N", 1000 + id);

    public static async Task<AnalisisHost> StartAsync(
        string? grafo = "grilla",
        IReadOnlyDictionary<string, string?>? settings = null,
        Action<InMemoryServicios>? servicios = null,
        Action<InMemoryRestricciones>? seed = null)
    {
        var s = new InMemoryServicios();
        if (servicios is null)
        {
            s.Filas.Add(Servicio(1, "Hospital", PuntoA, "Hospital A"));
            s.Filas.Add(Servicio(2, "Bomberos", PuntoB, "Bomberos B"));
        }
        else servicios(s);
        var hexagonos = new InMemoryHexagonos();
        var susceptibilidad = new InMemorySusceptibilidad();
        var conteos = new FakeConteoReportes();
        var escenarios = new InMemoryEscenarios();
        var values = new Dictionary<string, string?>();
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>()) values[key] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var ruteo = await RuteoHost.StartAsync(grafo, settings, seed, extraServices: services =>
        {
            services.AddSingleton<IServiciosRepository>(s);
            services.AddSingleton<IHexagonosRepository>(hexagonos);
            services.AddSingleton<ISusceptibilidadRepository>(susceptibilidad);
            services.AddSingleton<IConteoReportesSource>(conteos);
            services.AddSingleton<IEscenarioRepository>(escenarios);
            services.AddAlertaAnalisis(configuration);
        }, extraMap: app => app.MapAlertaAnalisis());
        return new AnalisisHost { Ruteo = ruteo, Servicios = s, Hexagonos = hexagonos, Susceptibilidad = susceptibilidad, Conteos = conteos, Escenarios = escenarios };
    }

    public Task<string> ConRoles(params string[] roles) => Ruteo.ConRoles(roles);
    public Task<string> Ciudadano() => Ruteo.Ciudadano();
    public Task<HttpResponseMessage> Get(string path, string? bearer = null) => Host.Send(HttpMethod.Get, path, bearer);
    public Task<HttpResponseMessage> Post(string path, object body, string? bearer) => Host.Send(HttpMethod.Post, path, bearer, body);

    public static async Task<JsonElement> Data(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");

    /// <summary>(idHex, costoMs) of each hexagon feature of an accessibility result, in response order.</summary>
    public static (string IdHex, long? CostoMs)[] Costos(JsonElement resultado) =>
        resultado.GetProperty("hexagonos").GetProperty("features").EnumerateArray()
            .Select(f => f.GetProperty("properties"))
            .Select(p => (p.GetProperty("idHex").GetString()!, p.GetProperty("costoMs").ValueKind == JsonValueKind.Null ? (long?)null : p.GetProperty("costoMs").GetInt64()))
            .ToArray();

    public static string Hex(ulong cell) => cell.ToString("x", CultureInfo.InvariantCulture);

    public ValueTask DisposeAsync() => Ruteo.DisposeAsync();
}
