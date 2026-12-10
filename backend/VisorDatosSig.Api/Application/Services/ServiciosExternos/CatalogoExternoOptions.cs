using System.Globalization;
using AlertaCore;

namespace VisorDatosSig.Api;

/// <summary>
/// Configuration of external OSM public APIs (Overpass / Nominatim) and interactive H3 expansion limits.
/// Environment names documented in <c>README.md</c> and <c>backend/README.md</c>.
/// </summary>
public sealed class CatalogoExternoOptions
{
    public const string DefaultOverpassUrl = "https://overpass-api.de/api/interpreter";
    public const string DefaultNominatimUrl = "https://nominatim.openstreetmap.org";
    public const string DefaultUserAgent = "AlertaCrucena-VisorDatosSIG/1.0";

    public string OverpassUrl { get; init; } = DefaultOverpassUrl;
    public string NominatimUrl { get; init; } = DefaultNominatimUrl;
    public string UserAgent { get; init; } = DefaultUserAgent;
    public int TimeoutSegundos { get; init; } = 45;
    public int MaxHexagonosPorExpansion { get; init; } = CatalogoServiciosEndpoints.MaxHexagonosPorDefecto;

    public static CatalogoExternoOptions From(IConfiguration configuration)
    {
        var overpass = configuration["CatalogoExterno:OverpassUrl"];
        var nominatim = configuration["CatalogoExterno:NominatimUrl"];
        var ua = configuration["CatalogoExterno:UserAgent"];
        return new CatalogoExternoOptions
        {
            OverpassUrl = string.IsNullOrWhiteSpace(overpass) ? DefaultOverpassUrl : overpass.Trim(),
            NominatimUrl = string.IsNullOrWhiteSpace(nominatim) ? DefaultNominatimUrl : nominatim.Trim().TrimEnd('/'),
            UserAgent = string.IsNullOrWhiteSpace(ua) ? DefaultUserAgent : ua.Trim(),
            TimeoutSegundos = ReadInt(configuration, "CatalogoExterno:TimeoutSegundos", 45, 5, 120),
            MaxHexagonosPorExpansion = ReadInt(configuration, "CatalogoExterno:MaxHexagonosPorExpansion", CatalogoServiciosEndpoints.MaxHexagonosPorDefecto, 1, AlertaH3.BBoxMaxCells)
        };
    }

    private static int ReadInt(IConfiguration configuration, string key, int fallback, int min, int max) =>
        int.TryParse(configuration[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v >= min && v <= max ? v : fallback;
}
