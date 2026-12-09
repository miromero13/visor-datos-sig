using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using AlertaCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace VisorDatosSig.Api.Tests;

/// <summary>Synthetic graphs of <c>engine/fixtures/equivalence</c> (test data only, never real data).</summary>
internal static class Fixtures
{
    public static string Directory { get; } = Find();

    private static string Find()
    {
        for (var directory = new DirectoryInfo(System.IO.Directory.GetCurrentDirectory()); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "engine", "fixtures", "equivalence");
            if (System.IO.Directory.Exists(candidate)) return candidate;
        }
        throw new InvalidOperationException("engine/fixtures/equivalence not found.");
    }

    public static string PathOf(string name) => Path.Combine(Directory, name + ".graph");

    /// <summary>A registry row for a fixture graph (snapshot date of every fixture: 2025-12-08T00:00:00Z).</summary>
    public static ArchivoGrafoVigente Archivo(string name, int id = 1, int idInstantanea = 10, string? suma = null, long? tamano = null)
    {
        var bytes = File.ReadAllBytes(PathOf(name));
        return new ArchivoGrafoVigente(
            id, idInstantanea, 1, "0.1.0", "grafos/" + name + ".graph", tamano ?? bytes.LongLength,
            suma ?? Convert.ToHexStringLower(SHA256.HashData(bytes)),
            DateTimeOffset.FromUnixTimeSeconds(1_765_152_000), DateTimeOffset.Parse("2026-12-08T10:00:00Z"));
    }
}

internal sealed class FakeArchivoGrafo : IArchivoGrafoVigenteSource
{
    public ArchivoGrafoVigente? Actual { get; set; }
    public Exception? Throw { get; set; }
    public Task<ArchivoGrafoVigente?> ObtenerAsync(CancellationToken cancellationToken) =>
        Throw is not null ? Task.FromException<ArchivoGrafoVigente?>(Throw) : Task.FromResult(Actual);
}

/// <summary>In-memory dbo.RestriccionesTramo with the semantics of SqlRestriccionRepository.</summary>
internal sealed class InMemoryRestricciones : IRestriccionRepository
{
    private readonly object sync = new();
    private long next = 1;
    public List<RestriccionTramo> Filas { get; } = new();

    public RestriccionTramo Add(int idInstantanea, long tramo, RestrictionKind tipo, DateTimeOffset desde, DateTimeOffset? hasta, uint? factor = null, bool activa = true, Guid? incidente = null)
    {
        lock (sync)
        {
            var fila = new RestriccionTramo(next++, tramo, idInstantanea, incidente, tipo, factor, desde, hasta, activa);
            Filas.Add(fila);
            return fila;
        }
    }

    public Task<IReadOnlyList<RestriccionTramo>> ListarActivasAsync(int idInstantanea, DateTimeOffset desde, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult<IReadOnlyList<RestriccionTramo>>(Filas
                .Where(r => r.IdInstantanea == idInstantanea && r.Activa && (r.Hasta is null || r.Hasta > desde))
                .OrderBy(r => r.IdRestriccion).ToList());
    }

    public Task<RestriccionTramo> InsertarAsync(int idInstantanea, NuevaRestriccion r, DateTimeOffset ahora, CancellationToken cancellationToken) =>
        Task.FromResult(Add(idInstantanea, r.IdTramo, r.Tipo, r.Desde, r.Hasta, r.Factor, incidente: r.IdIncidente));

    public Task<IReadOnlyList<RestriccionTramo>> ListarDeIncidenteAsync(Guid idIncidente, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult<IReadOnlyList<RestriccionTramo>>(Filas.Where(r => r.IdIncidente == idIncidente).OrderBy(r => r.IdRestriccion).ToList());
    }

    public Task<IReadOnlyList<RestriccionTramo>> ListarSinRemapearAsync(int idInstantanea, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult<IReadOnlyList<RestriccionTramo>>(Filas
                .Where(r => r.IdInstantanea != idInstantanea && r.Activa && (r.Hasta is null || r.Hasta > ahora))
                .OrderBy(r => r.IdRestriccion).ToList());
    }

    public Task<bool> ExpirarAsync(long idRestriccion, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var index = Filas.FindIndex(r => r.IdRestriccion == idRestriccion && r.Activa);
            if (index < 0) return Task.FromResult(false);
            Filas[index] = Filas[index] with { Activa = false };
            return Task.FromResult(true);
        }
    }
}

internal sealed class InMemoryRutasSolicitadas : IRutasSolicitadasRepository
{
    public ConcurrentQueue<RutaSolicitada> Filas { get; } = new();
    public Task RegistrarAsync(RutaSolicitada ruta, CancellationToken cancellationToken)
    {
        Filas.Enqueue(ruta);
        return Task.CompletedTask;
    }
}

internal sealed class FakeH3 : IH3Indexer
{
    public const ulong Celda = 0x872a1072bffffffUL;
    public ConcurrentQueue<(double Lat, double Lon, byte Resolution)> Calls { get; } = new();
    public ulong? Cell(double lat, double lon, byte resolution)
    {
        Calls.Enqueue((lat, lon, resolution));
        return Celda;
    }
}

/// <summary>An Alerta host with the routing endpoints over a fixture graph and in-memory storage.</summary>
internal sealed class RuteoHost : IAsyncDisposable
{
    public required AlertaHost Host { get; init; }
    public required FakeArchivoGrafo Fuente { get; init; }
    public required InMemoryRestricciones Restricciones { get; init; }
    public required InMemoryRutasSolicitadas Rutas { get; init; }
    public required FakeH3 H3 { get; init; }

    public GrafoVigenteService Grafos => Host.App.Services.GetRequiredService<GrafoVigenteService>();
    public RestriccionService Gestion => Host.App.Services.GetRequiredService<RestriccionService>();

    public static async Task<RuteoHost> StartAsync(string? grafo = "dos_caminos", IReadOnlyDictionary<string, string?>? settings = null, Action<InMemoryRestricciones>? seed = null, Action<IServiceCollection>? extraServices = null, Action<Microsoft.AspNetCore.Builder.WebApplication>? extraMap = null)
    {
        var fuente = new FakeArchivoGrafo { Actual = grafo is null ? null : Fixtures.Archivo(grafo) };
        var restricciones = new InMemoryRestricciones();
        seed?.Invoke(restricciones);
        var rutas = new InMemoryRutasSolicitadas();
        var h3 = new FakeH3();
        var values = new Dictionary<string, string?>
        {
            ["Ruteo:DirectorioGrafo"] = Fixtures.Directory,
            ["Ruteo:IntervaloRecargaSegundos"] = "3600"
        };
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>()) values[key] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var host = await AlertaHost.StartAsync(
            configure: c => { foreach (var (key, value) in values) c[key] = value; },
            services: s =>
            {
                s.AddSingleton<IArchivoGrafoVigenteSource>(fuente);
                s.AddSingleton<IRestriccionRepository>(restricciones);
                s.AddSingleton<IRutasSolicitadasRepository>(rutas);
                s.AddSingleton<IH3Indexer>(h3);
                s.AddAlertaRuteo(configuration);
                extraServices?.Invoke(s);
            },
            map: app =>
            {
                app.MapAlertaRuteo();
                extraMap?.Invoke(app);
            });
        return new RuteoHost { Host = host, Fuente = fuente, Restricciones = restricciones, Rutas = rutas, H3 = h3 };
    }

    public Task<string> Ciudadano() => Host.SignInAsync().ContinueWith(t => t.Result.AccessToken);

    public Task<string> ConRoles(params string[] roles) =>
        Host.SignInAs(Host.Store.Add("Persona " + string.Join("-", roles), string.Join("-", roles).ToLowerInvariant() + "@example.com", roles: roles));

    public Task<HttpResponseMessage> Ruta(string? bearer, object body) => Host.Send(HttpMethod.Post, "/api/rutas", bearer, body);

    public async ValueTask DisposeAsync() => await Host.DisposeAsync();

    public static async Task<JsonElement> Data(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");

    public static object Punto(double lat, double lon) => new { lat, lon };

    /// <summary>GeoJSON LineString from (lat, lon) pairs.</summary>
    public static object Linea(params (double Lat, double Lon)[] puntos) =>
        new { type = "LineString", coordinates = puntos.Select(p => new[] { p.Lon, p.Lat }).ToArray() };

    /// <summary>Encoded polyline (precision 5 or 6) from (lat, lon) pairs.</summary>
    public static string Polilinea(int precision, params (double Lat, double Lon)[] puntos)
    {
        var factor = Math.Pow(10, precision);
        var sb = new System.Text.StringBuilder();
        long lat0 = 0, lon0 = 0;
        foreach (var (lat, lon) in puntos)
        {
            long la = (long)Math.Round(lat * factor), lo = (long)Math.Round(lon * factor);
            Encode(sb, la - lat0);
            Encode(sb, lo - lon0);
            lat0 = la;
            lon0 = lo;
        }
        return sb.ToString();

        static void Encode(System.Text.StringBuilder sb, long v)
        {
            v = v < 0 ? ~(v << 1) : v << 1;
            while (v >= 0x20)
            {
                sb.Append((char)((0x20 | (int)(v & 0x1f)) + 63));
                v >>= 5;
            }
            sb.Append((char)(v + 63));
        }
    }

    public static long[] Tramos(JsonElement data) =>
        data.GetProperty("ruta").GetProperty("tramos").EnumerateArray().Select(t => t.GetProperty("idTramo").GetInt64()).ToArray();
}
