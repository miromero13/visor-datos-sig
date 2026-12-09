using System.Globalization;
using AlertaCore;

namespace VisorDatosSig.Api;

/// <summary>
/// Configuration of the spatial analysis (plan Etapa 9, T25). Environment names (see <c>backend/docs/analisis.md</c>):
/// <list type="bullet">
/// <item><c>Analisis__UmbralMinutos</c>: minutes to the nearest service above which a hexagon's population counts in
/// the indicator. <b>No default</b>: the plan asks for a configurable and justified threshold and S5 forbids invented
/// figures, so without it the indicator is null and the response says so.</item>
/// <item><c>Analisis__UmbralJustificacion</c>: the source or reason of the threshold; the threshold applies only with it.</item>
/// <item><c>Analisis__GiAnillos</c> (default 1, 1..10): H3 rings of the Gi* neighbourhood (first-order contiguity).</item>
/// <item><c>Analisis__GiAlfa</c> (default 0.05, 0..0.5): significance level of the Gi* cells reported.</item>
/// <item><c>Analisis__RecargaDatosSegundos</c> (default 300): how long services, population and susceptibility read
/// from SQL Server are kept in memory.</item>
/// <item><c>Analisis__MaxTramosSusceptibilidad</c> (default 5000, 1..50000): most segments per susceptibility query.</item>
/// <item><c>Analisis__MaxEscenarios</c> (default 100, 1..1000): most saved scenarios listed.</item>
/// </list>
/// </summary>
public sealed class AnalisisOptions
{
    public double? UmbralMinutos { get; init; }
    public string? UmbralJustificacion { get; init; }
    public int GiAnillos { get; init; } = 1;
    public double GiAlfa { get; init; } = 0.05;
    public TimeSpan RecargaDatos { get; init; } = TimeSpan.FromSeconds(300);
    public int MaxTramosSusceptibilidad { get; init; } = 5000;
    public int MaxEscenarios { get; init; } = 100;

    /// <summary>The threshold in force: both the minutes and their justification are configured.</summary>
    public bool UmbralVigente => UmbralMinutos is not null && !string.IsNullOrWhiteSpace(UmbralJustificacion);

    public static AnalisisOptions From(IConfiguration configuration)
    {
        double? umbral = double.TryParse(configuration["Analisis:UmbralMinutos"], NumberStyles.Float, CultureInfo.InvariantCulture, out var u) && double.IsFinite(u) && u > 0 ? u : null;
        var justificacion = configuration["Analisis:UmbralJustificacion"];
        return new AnalisisOptions
        {
            UmbralMinutos = umbral,
            UmbralJustificacion = string.IsNullOrWhiteSpace(justificacion) ? null : justificacion.Trim(),
            GiAnillos = ReadInt(configuration, "Analisis:GiAnillos", 1, 1, AlertaStats.GiStarMaxRings),
            GiAlfa = double.TryParse(configuration["Analisis:GiAlfa"], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && a > 0 && a <= 0.5 ? a : 0.05,
            RecargaDatos = TimeSpan.FromSeconds(ReadInt(configuration, "Analisis:RecargaDatosSegundos", 300, 1, 86_400)),
            MaxTramosSusceptibilidad = ReadInt(configuration, "Analisis:MaxTramosSusceptibilidad", 5000, 1, 50_000),
            MaxEscenarios = ReadInt(configuration, "Analisis:MaxEscenarios", 100, 1, 1000)
        };
    }

    private static int ReadInt(IConfiguration configuration, string key, int fallback, int min, int max) =>
        int.TryParse(configuration[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v >= min && v <= max ? v : fallback;
}

/// <summary>Service types of the accessibility analysis (plan E9.1): hospitals and fire stations.</summary>
public static class TiposServicio
{
    public const string Hospital = "Hospital";
    public const string Bomberos = "Bomberos";
    public static readonly IReadOnlyList<string> Todos = [Hospital, Bomberos];

    public static string? Normalizar(string? tipo) => Todos.FirstOrDefault(t => string.Equals(t, tipo?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>A row of <c>dbo.Servicios</c> (Hospital or Bomberos) with its source and date (D8).</summary>
public sealed record ServicioEmergencia(
    int IdServicio,
    string Tipo,
    string? Nombre,
    double Lat,
    double Lon,
    string? Fuente,
    DateTimeOffset? FechaFuente,
    string OsmTipo,
    long OsmId);

public interface IServiciosRepository
{
    /// <summary>Hospital and Bomberos rows of <c>dbo.Servicios</c>, by type and OSM element.</summary>
    Task<IReadOnlyList<ServicioEmergencia>> ListarAsync(CancellationToken cancellationToken);
}

/// <summary>A row of <c>dbo.Hexagonos</c>: population of an H3 resolution-9 cell with its source and date.</summary>
public sealed record PoblacionHex(long IdHex, decimal Poblacion, string Fuente, DateOnly FechaFuente);

public interface IHexagonosRepository
{
    Task<IReadOnlyList<PoblacionHex>> ListarAsync(CancellationToken cancellationToken);
}

/// <summary>A row of <c>dbo.SusceptibilidadTramo</c> (one model version of one snapshot).</summary>
public sealed record SusceptibilidadFila(long IdTramo, string VersionModelo, decimal Indice, string Clase, string Fuente, DateOnly FechaModelo);

public interface ISusceptibilidadRepository
{
    /// <summary>The most recently loaded model version of the snapshot <paramref name="idInstantanea"/>.</summary>
    Task<IReadOnlyList<SusceptibilidadFila>> ListarAsync(int idInstantanea, CancellationToken cancellationToken);
}

/// <summary>Window and filters of the Gi* concentration (plan E9.2): reports at or after Desde and before Hasta.</summary>
public sealed record FiltroConcentracion(DateTimeOffset Desde, DateTimeOffset Hasta, string? Categoria, int? IdTipo);

/// <summary>Reports in an H3 resolution-9 cell.</summary>
public sealed record ConteoCelda(long Celda, int Reportes);

public interface IConteoReportesSource
{
    /// <summary>Reports per cell (<c>Incidentes.CeldaH3</c>), excluding Rechazado and Fusionado.</summary>
    Task<IReadOnlyList<ConteoCelda>> ContarAsync(FiltroConcentracion filtro, CancellationToken cancellationToken);
}

/// <summary>A segment of a scenario: same fields as an engine restriction (null window = always on, like the Mesa's manual segments).</summary>
public sealed record TramoEscenario(long IdTramo, RestrictionKind Tipo, uint? Factor, DateTimeOffset? Desde, DateTimeOffset? Hasta)
{
    public Restriction ParaMotor() => new(
        IdTramo,
        Tipo,
        Tipo == RestrictionKind.Penalizacion ? Factor ?? 1000 : 0,
        Desde?.ToUnixTimeSeconds() ?? 0,
        Hasta?.ToUnixTimeSeconds() ?? long.MaxValue);
}

/// <summary>Cost in ms to the nearest service of an H3 cell; null = no route.</summary>
public sealed record ResultadoCelda(long IdHex, long? CostoMs)
{
    /// <summary>Minutes rounded up, as alerta-core publishes them (<c>CellAccess::minutes_ceil</c>).</summary>
    public int? Minutos => CostoMs is { } ms ? (int)((ms + 59_999) / 60_000) : null;
}

/// <summary>A row of <c>dbo.EscenariosAccesibilidad</c>; <see cref="Resumen"/> is JSON.</summary>
public sealed record EscenarioGuardado(
    int IdEscenario,
    string Tipo,
    string? Nombre,
    DateTimeOffset Fecha,
    DateTimeOffset Instante,
    int IdArchivoGrafo,
    int IdInstantanea,
    string SumaGrafo,
    string SumaServicios,
    double MaxAjusteM,
    IReadOnlyList<TramoEscenario> Tramos,
    string Resumen,
    int DuracionCalculoMs);

/// <summary>A scenario to save with its results by service type.</summary>
public sealed record NuevoEscenario(
    string Tipo,
    string? Nombre,
    DateTimeOffset Fecha,
    DateTimeOffset Instante,
    int IdArchivoGrafo,
    int IdInstantanea,
    string SumaGrafo,
    string SumaServicios,
    double MaxAjusteM,
    IReadOnlyList<TramoEscenario> Tramos,
    string Resumen,
    int DuracionCalculoMs,
    IReadOnlyDictionary<string, IReadOnlyList<ResultadoCelda>> Resultados);

public interface IEscenarioRepository
{
    /// <summary>Stores the scenario and its results in one transaction.</summary>
    Task<EscenarioGuardado> GuardarAsync(NuevoEscenario escenario, CancellationToken cancellationToken);

    /// <summary>Saved scenarios, newest first.</summary>
    Task<IReadOnlyList<EscenarioGuardado>> ListarAsync(int maximo, CancellationToken cancellationToken);

    Task<EscenarioGuardado?> ObtenerAsync(int idEscenario, CancellationToken cancellationToken);

    /// <summary>Results of one service type, by cell.</summary>
    Task<IReadOnlyList<ResultadoCelda>> ResultadosAsync(int idEscenario, string tipoServicio, CancellationToken cancellationToken);
}
