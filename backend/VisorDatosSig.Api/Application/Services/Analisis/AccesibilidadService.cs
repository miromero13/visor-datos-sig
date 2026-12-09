using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AlertaCore;

namespace VisorDatosSig.Api;

/// <summary>Services, population and susceptibility read from SQL Server, kept in memory for <see cref="AnalisisOptions.RecargaDatos"/>.</summary>
public sealed class DatosAnalisis(
    IServiciosRepository servicios,
    IHexagonosRepository hexagonos,
    ISusceptibilidadRepository susceptibilidad,
    AnalisisOptions options,
    TimeProvider time)
{
    private readonly Cache<IReadOnlyList<ServicioEmergencia>> cacheServicios = new();
    private readonly Cache<IReadOnlyDictionary<long, PoblacionHex>> cachePoblacion = new();
    private readonly ConcurrentDictionary<int, Cache<IReadOnlyList<SusceptibilidadFila>>> cacheSusceptibilidad = new();

    /// <summary>Hospitals and fire stations, Hospital first, each by IdServicio.</summary>
    public Task<IReadOnlyList<ServicioEmergencia>> ServiciosAsync(CancellationToken cancellationToken) =>
        cacheServicios.GetAsync(time, options.RecargaDatos, async ct =>
        {
            var filas = await servicios.ListarAsync(ct);
            return filas
                .Where(s => TiposServicio.Normalizar(s.Tipo) is not null)
                .Select(s => s with { Tipo = TiposServicio.Normalizar(s.Tipo)! })
                .OrderBy(s => TiposServicio.Todos.ToList().IndexOf(s.Tipo)).ThenBy(s => s.IdServicio)
                .ToList();
        }, cancellationToken);

    public Task<IReadOnlyDictionary<long, PoblacionHex>> PoblacionAsync(CancellationToken cancellationToken) =>
        cachePoblacion.GetAsync(time, options.RecargaDatos, async ct =>
        {
            var filas = await hexagonos.ListarAsync(ct);
            var mapa = new Dictionary<long, PoblacionHex>();
            foreach (var f in filas) mapa[f.IdHex] = f;
            return (IReadOnlyDictionary<long, PoblacionHex>)mapa;
        }, cancellationToken);

    public Task<IReadOnlyList<SusceptibilidadFila>> SusceptibilidadAsync(int idInstantanea, CancellationToken cancellationToken) =>
        cacheSusceptibilidad.GetOrAdd(idInstantanea, _ => new Cache<IReadOnlyList<SusceptibilidadFila>>())
            .GetAsync(time, options.RecargaDatos, ct => susceptibilidad.ListarAsync(idInstantanea, ct), cancellationToken);

    private sealed class Cache<T> where T : class
    {
        private readonly SemaphoreSlim gate = new(1, 1);
        private T? valor;
        private DateTimeOffset vence;

        public async Task<T> GetAsync(TimeProvider time, TimeSpan duracion, Func<CancellationToken, Task<T>> cargar, CancellationToken cancellationToken)
        {
            if (Volatile.Read(ref valor) is { } v && time.GetUtcNow() < vence) return v;
            await gate.WaitAsync(cancellationToken);
            try
            {
                if (valor is { } w && time.GetUtcNow() < vence) return w;
                var nuevo = await cargar(cancellationToken);
                vence = time.GetUtcNow() + duracion;
                Volatile.Write(ref valor, nuevo);
                return nuevo;
            }
            finally
            {
                gate.Release();
            }
        }
    }
}

/// <summary>Accessibility of one service type: cost per H3 cell and which services were snapped to the network.</summary>
public sealed record ResultadoServicio(string Tipo, IReadOnlyList<ResultadoCelda> Celdas, int ServiciosEnRed, IReadOnlyList<int> ServiciosFueraDeRed);

/// <summary>An accessibility computation for every service type over one graph, one service set and one restriction set.</summary>
public sealed record ResultadoAccesibilidad(
    string Escenario,
    DateTimeOffset Instante,
    GrafoCargado Grafo,
    string SumaServicios,
    IReadOnlyList<ServicioEmergencia> Servicios,
    int Restricciones,
    IReadOnlyDictionary<string, ResultadoServicio> PorTipo,
    double Ms,
    DateTimeOffset CalculadoEn,
    bool EnCache);

/// <summary>
/// Accessibility to emergency services (plan E9.1, T25) with alerta-core through alerta-ffi: multi-source Dijkstra from
/// the snapped services to every H3 resolution-9 cell of the graph. Scenarios: <b>Base</b> (no restrictions),
/// <b>Actual</b> (restrictions in force now: blocks and penalties, D29/D39) and <b>Simulado</b> (the segments of a
/// Mesa scenario). Base and Actual are cached by (graph SHA-256, service set, restrictions in force) and recomputed when
/// any of them changes; every computation is timed and logged. Services are snapped with <see cref="RuteoOptions.MaxAjusteCm"/>,
/// the same distance as <c>POST /api/rutas</c> and the Mesa (V40); a service farther from the network is left out and reported.
/// </summary>
public sealed class AccesibilidadService(GrafoVigenteService grafos, DatosAnalisis datos, RuteoOptions ruteo, TimeProvider time, ILogger<AccesibilidadService> logger)
{
    public const string Base = "Base";
    public const string Actual = "Actual";
    public const string Simulado = "Simulado";

    private readonly SemaphoreSlim gateBase = new(1, 1);
    private readonly SemaphoreSlim gateActual = new(1, 1);
    private (string Clave, ResultadoAccesibilidad Resultado)? cacheBase;
    private (string Clave, ResultadoAccesibilidad Resultado)? cacheActual;
    private readonly ConcurrentDictionary<string, IReadOnlyList<ulong>> celdasRed = new();

    /// <summary>The base scenario of the loaded graph, or null when no graph is loaded.</summary>
    public async Task<ResultadoAccesibilidad?> BaseAsync(CancellationToken cancellationToken)
    {
        if (grafos.Estado is not { } estado) return null;
        var servicios = await datos.ServiciosAsync(cancellationToken);
        var suma = SumaServicios(servicios);
        var clave = estado.Grafo.Archivo.Suma + "|" + suma;
        return await Cacheado(gateBase, () => cacheBase, v => cacheBase = v, clave,
            () => Calcular(Base, estado.Grafo, servicios, suma, [], time.GetUtcNow()), cancellationToken);
    }

    /// <summary>The current scenario (restrictions in force now), or null when no graph is loaded.</summary>
    public async Task<ResultadoAccesibilidad?> ActualAsync(CancellationToken cancellationToken)
    {
        if (grafos.Estado is not { } estado) return null;
        var servicios = await datos.ServiciosAsync(cancellationToken);
        var suma = SumaServicios(servicios);
        var ahora = time.GetUtcNow();
        var vigentes = estado.Restricciones.Where(r => r.VigenteEn(ahora)).OrderBy(r => r.IdRestriccion).ToList();
        var clave = estado.Grafo.Archivo.Suma + "|" + suma + "|" + string.Join(";", vigentes.Select(r =>
            string.Create(CultureInfo.InvariantCulture, $"{r.IdRestriccion}:{r.IdTramo}:{r.Tipo}:{r.Factor}")));
        return await Cacheado(gateActual, () => cacheActual, v => cacheActual = v, clave,
            () => Calcular(Actual, estado.Grafo, servicios, suma, vigentes.Select(r => r.ParaMotor()).ToList(), ahora), cancellationToken);
    }

    /// <summary>A simulated scenario: exactly <paramref name="tramos"/> at <paramref name="instante"/>, never cached.</summary>
    public async Task<ResultadoAccesibilidad?> SimuladoAsync(IReadOnlyList<TramoEscenario> tramos, DateTimeOffset instante, CancellationToken cancellationToken)
    {
        if (grafos.Estado is not { } estado) return null;
        var servicios = await datos.ServiciosAsync(cancellationToken);
        return Calcular(Simulado, estado.Grafo, servicios, SumaServicios(servicios), tramos.Select(t => t.ParaMotor()).ToList(), instante);
    }

    /// <summary>The H3 resolution-9 cells that contain graph nodes (the area the accessibility covers), by cell.</summary>
    public IReadOnlyList<ulong> CeldasDeRed(GrafoCargado grafo) =>
        celdasRed.GetOrAdd(grafo.Archivo.Suma, _ => grafo.Grafo.Accessibility([], [], 0).Select(c => c.Cell).ToArray());

    /// <summary>SHA-256 of the service set (id, type and position of each service).</summary>
    public static string SumaServicios(IReadOnlyList<ServicioEmergencia> servicios)
    {
        var texto = string.Join("\n", servicios.OrderBy(s => s.IdServicio).Select(s =>
            string.Create(CultureInfo.InvariantCulture, $"{s.IdServicio}|{s.Tipo}|{E7(s.Lat)}|{E7(s.Lon)}")));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(texto)));
    }

    private static int E7(double grados) => (int)Math.Round(grados * 1e7, MidpointRounding.AwayFromZero);

    private static async Task<ResultadoAccesibilidad> Cacheado(
        SemaphoreSlim gate,
        Func<(string Clave, ResultadoAccesibilidad Resultado)?> leer,
        Action<(string Clave, ResultadoAccesibilidad Resultado)> escribir,
        string clave,
        Func<ResultadoAccesibilidad> calcular,
        CancellationToken cancellationToken)
    {
        if (leer() is { } c && c.Clave == clave) return c.Resultado with { EnCache = true };
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (leer() is { } d && d.Clave == clave) return d.Resultado with { EnCache = true };
            var r = calcular();
            escribir((clave, r));
            return r;
        }
        finally
        {
            gate.Release();
        }
    }

    private ResultadoAccesibilidad Calcular(string escenario, GrafoCargado grafo, IReadOnlyList<ServicioEmergencia> servicios, string sumaServicios, IReadOnlyList<Restriction> restricciones, DateTimeOffset instante)
    {
        var reloj = Stopwatch.StartNew();
        var porTipo = new Dictionary<string, ResultadoServicio>();
        using var conjunto = restricciones.Count == 0 ? null : grafo.Grafo.Restrictions(restricciones, instante.ToUnixTimeSeconds());
        foreach (var tipo in TiposServicio.Todos)
        {
            var enRed = new List<Coord>();
            var fuera = new List<int>();
            foreach (var s in servicios.Where(s => s.Tipo == tipo))
            {
                var punto = new Coord(E7(s.Lat), E7(s.Lon));
                SnapStatus estado;
                try
                {
                    estado = grafo.Grafo.Snap(punto, ruteo.MaxAjusteCm).Status;
                }
                catch (AlertaException)
                {
                    estado = SnapStatus.FueraDeRed;
                }
                if (estado == SnapStatus.Ok) enRed.Add(punto);
                else fuera.Add(s.IdServicio);
            }
            var celdas = grafo.Grafo.Accessibility([], enRed, ruteo.MaxAjusteCm, conjunto)
                .Select(c => new ResultadoCelda(unchecked((long)c.Cell), c.MinCostMs is { } ms ? checked((long)ms) : null))
                .ToList();
            porTipo[tipo] = new ResultadoServicio(tipo, celdas, enRed.Count, fuera);
        }
        reloj.Stop();
        var ms = Math.Round(reloj.Elapsed.TotalMilliseconds, 2);
        logger.LogInformation(
            "AlertaAccesibilidad: escenario {Escenario} calculado en {Ms} ms. IdArchivoGrafo={IdArchivoGrafo} Celdas={Celdas} Hospitales={Hospitales} Bomberos={Bomberos} Restricciones={Restricciones}",
            escenario, ms, grafo.Archivo.IdArchivoGrafo, porTipo[TiposServicio.Hospital].Celdas.Count,
            porTipo[TiposServicio.Hospital].ServiciosEnRed, porTipo[TiposServicio.Bomberos].ServiciosEnRed, restricciones.Count);
        return new ResultadoAccesibilidad(escenario, instante, grafo, sumaServicios, servicios, restricciones.Count, porTipo, ms, time.GetUtcNow(), false);
    }
}
