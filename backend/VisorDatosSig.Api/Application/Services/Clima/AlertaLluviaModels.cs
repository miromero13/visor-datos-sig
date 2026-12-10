using System.Globalization;

namespace VisorDatosSig.Api;

/// <summary>Alert levels of <c>dbo.AlertasLluvia.Nivel</c> (plan E9.4, §7.5; T26).</summary>
public static class NivelesAlertaLluvia
{
    public const string SinUmbralCalibrado = "SinUmbralCalibrado";
    public const string Normal = "Normal";
    public const string Amarilla = "Amarilla";
    public const string Naranja = "Naranja";
    public const string Roja = "Roja";

    public static readonly IReadOnlyList<string> Calibrables = [Amarilla, Naranja, Roja];

    public static bool EsActiva(string nivel) => nivel is Amarilla or Naranja or Roja;

    public static string? NormalizarCalibrable(string? nivel) =>
        Calibrables.FirstOrDefault(n => string.Equals(n, nivel?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static byte OrdenCalibrable(string nivel) => nivel switch
    {
        Amarilla => 1,
        Naranja => 2,
        Roja => 3,
        _ => throw new ArgumentOutOfRangeException(nameof(nivel))
    };
}

/// <summary>
/// Configuration of the E9.4 rain alert (Open-Meteo, D35; P9). Environment names (documented in <c>backend/README.md</c>):
/// <c>AlertaLluvia__BaseUrl</c>, <c>AlertaLluvia__Latitud</c>, <c>AlertaLluvia__Longitud</c>,
/// <c>AlertaLluvia__IntervaloSondeoSegundos</c>, <c>AlertaLluvia__HorasObservadas</c>, <c>AlertaLluvia__HorasPronostico</c>,
/// <c>AlertaLluvia__TimeoutSegundos</c>, <c>AlertaLluvia__DesactualizadoHoras</c>, <c>AlertaLluvia__RadioDrenajeMetros</c>,
/// <c>AlertaLluvia__RetencionHorariaDias</c>.
/// </summary>
public sealed class AlertaLluviaOptions
{
    public const string FuenteOpenMeteo = "Open-Meteo (https://open-meteo.com)";
    public const string AtribucionOpenMeteo = "Datos meteorológicos de Open-Meteo (CC BY 4.0); condiciones de uso para servicio público pendientes de confirmación (P9).";
    public const int MaxFuente = 400;
    public const int RetencionHorariaPorDefecto = 30;
    public const int RetencionHorariaMinima = 1;
    public const int RetencionHorariaMaxima = 3650;

    /// <summary>How often the hosted job deletes the stored hours older than the retention.</summary>
    public static readonly TimeSpan IntervaloPurgaHoraria = TimeSpan.FromHours(1);

    public string BaseUrl { get; init; } = "https://api.open-meteo.com/v1/forecast";
    public double Latitud { get; init; } = -17.7833;
    public double Longitud { get; init; } = -63.1821;
    public int IntervaloSondeoSegundos { get; init; } = 1800;
    public int HorasObservadas { get; init; } = 24;
    public int HorasPronostico { get; init; } = 24;
    public int TimeoutSegundos { get; init; } = 15;
    public int DesactualizadoHoras { get; init; } = 3;
    public double RadioDrenajeMetros { get; init; } = 100;

    /// <summary>
    /// Days an hour of <c>dbo.LluviaHoraria</c> is kept (default 30, from 1 to 3650). The minimum of one day keeps the
    /// windows of C4 (last 6 h) and C6 (at most 6 h) whole.
    /// </summary>
    public int RetencionHorariaDias { get; init; } = RetencionHorariaPorDefecto;

    /// <summary>Stored hours before this instant are deleted; the hour exactly at the cutoff stays.</summary>
    public DateTimeOffset CorteRetencionHoraria(DateTimeOffset ahora) => ahora.AddDays(-RetencionHorariaDias);

    public static AlertaLluviaOptions From(IConfiguration configuration)
    {
        var baseUrl = configuration["AlertaLluvia:BaseUrl"];
        return new AlertaLluviaOptions
        {
            BaseUrl = string.IsNullOrWhiteSpace(baseUrl) ? "https://api.open-meteo.com/v1/forecast" : baseUrl.Trim(),
            Latitud = ReadDouble(configuration, "AlertaLluvia:Latitud", -17.7833, -90, 90),
            Longitud = ReadDouble(configuration, "AlertaLluvia:Longitud", -63.1821, -180, 180),
            IntervaloSondeoSegundos = ReadInt(configuration, "AlertaLluvia:IntervaloSondeoSegundos", 1800, 0, 86_400),
            HorasObservadas = ReadInt(configuration, "AlertaLluvia:HorasObservadas", 24, 1, 72),
            HorasPronostico = ReadInt(configuration, "AlertaLluvia:HorasPronostico", 24, 1, 72),
            TimeoutSegundos = ReadInt(configuration, "AlertaLluvia:TimeoutSegundos", 15, 1, 120),
            DesactualizadoHoras = ReadInt(configuration, "AlertaLluvia:DesactualizadoHoras", 3, 1, 48),
            RadioDrenajeMetros = ReadDouble(configuration, "AlertaLluvia:RadioDrenajeMetros", 100, 10, 2000),
            RetencionHorariaDias = ReadInt(configuration, "AlertaLluvia:RetencionHorariaDias", RetencionHorariaPorDefecto, RetencionHorariaMinima, RetencionHorariaMaxima)
        };
    }

    private static int ReadInt(IConfiguration configuration, string key, int fallback, int min, int max) =>
        int.TryParse(configuration[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v >= min && v <= max ? v : fallback;

    private static double ReadDouble(IConfiguration configuration, string key, double fallback, double min, double max) =>
        double.TryParse(configuration[key], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) && v >= min && v <= max ? v : fallback;
}

/// <summary>A row of <c>dbo.UmbralesAlertaLluvia</c> (seeded NULL until calibrated with historical events).</summary>
public sealed record UmbralAlertaLluvia(
    string Nivel,
    byte Orden,
    decimal? UmbralMm,
    byte VentanaHoras,
    string? Fuente,
    DateOnly? FechaCalibracion,
    Guid? ActualizadoPor,
    DateTimeOffset? FechaActualizacion)
{
    public bool Calibrado => UmbralMm is > 0 && !string.IsNullOrWhiteSpace(Fuente);
}

/// <summary>A row of <c>dbo.AlertasLluvia</c> (§7.5, D35).</summary>
public sealed record AlertaLluvia(
    int IdAlerta,
    DateTimeOffset FechaPronostico,
    string Fuente,
    decimal LluviaObservadaMm,
    decimal PrecipitacionMm,
    decimal PrecipitacionMaxHorariaMm,
    string Nivel,
    decimal? Umbral,
    string? FuenteUmbral,
    DateTimeOffset VigenteDesde,
    DateTimeOffset VigenteHasta)
{
    public bool EstaActiva(DateTimeOffset ahora) => NivelesAlertaLluvia.EsActiva(Nivel) && VigenteHasta >= ahora;
}

/// <summary>
/// Observed and forecast precipitation returned by Open-Meteo for Santa Cruz (D35). <see cref="Horas"/> is the hourly
/// series as received (only hours with a value; S30 C4), stored at each poll in <c>dbo.LluviaHoraria</c>.
/// </summary>
public sealed record LecturaOpenMeteo(
    DateTimeOffset FechaPronostico,
    string Fuente,
    decimal LluviaObservadaMm,
    decimal PrecipitacionMm,
    decimal PrecipitacionMaxHorariaMm,
    IReadOnlyList<HoraLluvia>? Horas = null);

/// <summary>
/// One hour of the Open-Meteo series: <see cref="Hora"/> is the hour stamp of Open-Meteo (UTC), the precipitation in mm
/// and whether the hour had already passed when it was read (<see cref="Observada"/>) or was forecast.
/// </summary>
public sealed record HoraLluvia(DateTimeOffset Hora, decimal PrecipitacionMm, bool Observada);

/// <summary>Stored hours of a window and the time of the last poll that stored any (null if never).</summary>
public sealed record SerieLluvia(DateTimeOffset? UltimaLectura, IReadOnlyList<HoraLluvia> Horas);

/// <summary>Hourly series of <c>dbo.LluviaHoraria</c> (script 23): one row per hour, the last poll wins.</summary>
public interface ILluviaHorariaRepository
{
    Task GuardarAsync(DateTimeOffset leidaEn, IReadOnlyList<HoraLluvia> horas, CancellationToken cancellationToken);

    /// <summary>Hours from <paramref name="desde"/> to <paramref name="hasta"/> (both included), oldest first.</summary>
    Task<SerieLluvia> ListarAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken cancellationToken);

    /// <summary>Deletes the hours before <paramref name="antes"/> (the hour exactly at it stays); returns how many.</summary>
    Task<int> BorrarAnterioresAsync(DateTimeOffset antes, CancellationToken cancellationToken);
}

/// <summary>Deletes the stored hours older than <c>AlertaLluvia__RetencionHorariaDias</c> (run by the hosted job every hour).</summary>
public sealed class RetencionLluviaHoraria(ILluviaHorariaRepository repositorio, AlertaLluviaOptions options, TimeProvider time)
{
    public Task<int> PurgarAsync(CancellationToken cancellationToken) =>
        repositorio.BorrarAnterioresAsync(options.CorteRetencionHoraria(time.GetUtcNow()), cancellationToken);
}

/// <summary>The forecast of <c>GET /api/public/clima/pronostico</c> (S30 C4).</summary>
public sealed record PronosticoLluvia(DateTimeOffset? GeneradoEn, decimal? UmbralMmHora, IReadOnlyList<HoraLluvia> Horas)
{
    public const string Fuente = "Open-Meteo";
    public const int HorasObservadas = 6;
    public const int HorasPronostico = 12;

    /// <summary>The stored hours read for a forecast: the last 6 h and the next 12 h.</summary>
    public static (DateTimeOffset Desde, DateTimeOffset Hasta) Ventana(DateTimeOffset ahora) =>
        (ahora.AddHours(-HorasObservadas), ahora.AddHours(HorasPronostico));

    /// <summary>
    /// Hours after <c>ahora − 6 h</c> up to <c>ahora + 12 h</c> as stored (nothing is filled in), and the hourly threshold
    /// (<see cref="UmbralHorario"/>).
    /// </summary>
    public static PronosticoLluvia Construir(SerieLluvia serie, IReadOnlyList<UmbralAlertaLluvia> umbrales, DateTimeOffset ahora)
    {
        var (desde, hasta) = Ventana(ahora);
        return new PronosticoLluvia(
            serie.UltimaLectura,
            UmbralHorario(umbrales),
            serie.Horas.Where(h => h.Hora > desde && h.Hora <= hasta).OrderBy(h => h.Hora).ToList());
    }

    /// <summary>
    /// The calibrated threshold of the lowest level whose window is one hour (mm in one hour); null when no level is
    /// calibrated with a one-hour window. A threshold of a longer window is never divided into an hourly one.
    /// </summary>
    public static decimal? UmbralHorario(IReadOnlyList<UmbralAlertaLluvia> umbrales) =>
        umbrales.Where(u => u.Calibrado && u.VentanaHoras == 1).OrderBy(u => u.Orden).Select(u => u.UmbralMm).FirstOrDefault();
}

/// <summary>A drainage feature from <c>dbo.RedDrenaje</c> (canal, drain or ditch) with its representative point.</summary>
public sealed record ElementoDrenaje(long IdDrenaje, string Tipo, string? Nombre, double Lat, double Lon);

/// <summary>A prioritized drain/canal/sumidero near a high-susceptibility road segment during an active rain alert.</summary>
public sealed record ElementoPriorizado(
    string Origen,
    string IdElemento,
    string Tipo,
    string Nombre,
    double Lat,
    double Lon,
    long IdTramoCercano,
    decimal SusceptibilidadIndice,
    string SusceptibilidadClase,
    double DistanciaM,
    string PrioridadSugerida);

public interface IOpenMeteoClient
{
    Task<LecturaOpenMeteo> ConsultarAsync(CancellationToken cancellationToken);
}

public interface IAlertaLluviaRepository
{
    Task<IReadOnlyList<UmbralAlertaLluvia>> ListarUmbralesAsync(CancellationToken cancellationToken);
    Task GuardarUmbralesAsync(IReadOnlyList<UmbralAlertaLluvia> umbrales, CancellationToken cancellationToken);
    Task<AlertaLluvia?> ObtenerUltimaAsync(CancellationToken cancellationToken);
    Task<AlertaLluvia> InsertarAlertaAsync(AlertaLluvia alerta, CancellationToken cancellationToken);
}

public interface IRedDrenajeRepository
{
    Task<IReadOnlyList<ElementoDrenaje>> ListarAsync(CancellationToken cancellationToken);
}
