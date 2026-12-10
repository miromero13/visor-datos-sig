using AlertaCore;

namespace VisorDatosSig.Api;

/// <summary>
/// Configuration of the hybrid routing (plan §5.2, Etapa 4). Environment names:
/// <c>Ruteo__DirectorioGrafo</c> (folder with the graph files; <c>ArchivosGrafo.Ruta</c> is resolved by file name
/// inside it), <c>Ruteo__ToleranciaMetros</c> (default 15), <c>Ruteo__MaxAjusteMetros</c> (default 250),
/// <c>Ruteo__IntervaloRecargaSegundos</c> (default 60) and <c>Ruteo__MaxTramosPorConsulta</c> (default 200; 1 to 5000:
/// segments per <c>GET /api/tramos</c> and per re-validation of a restriction).
/// </summary>
public sealed class RuteoOptions
{
    public const byte CeldaH3Resolucion = 7;

    /// <summary>Folder that holds the published graph files (a volume in production).</summary>
    public string? DirectorioGrafo { get; init; }

    /// <summary>Distance in meters (UTM 20S) under which an OSRM geometry counts as running along a restricted segment.</summary>
    public double ToleranciaMetros { get; init; } = 15;

    /// <summary>Maximum distance in meters from a point to the network; beyond it the answer is <c>FueraDeRed</c>.</summary>
    public double MaxAjusteMetros { get; init; } = 250;

    /// <summary>How often the API looks for a new current graph file and reloads the restrictions.</summary>
    public TimeSpan IntervaloRecarga { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Most segment ids accepted by <c>GET /api/tramos</c> and by <c>POST /api/restricciones/{id}/revalidar</c>.</summary>
    public int MaxTramosPorConsulta { get; init; } = 200;

    public uint MaxAjusteCm => (uint)Math.Clamp(Math.Round(MaxAjusteMetros * 100), 0, uint.MaxValue);

    public static RuteoOptions From(IConfiguration configuration) => new()
    {
        DirectorioGrafo = string.IsNullOrWhiteSpace(configuration["Ruteo:DirectorioGrafo"]) ? null : configuration["Ruteo:DirectorioGrafo"]!.Trim(),
        ToleranciaMetros = ReadPositive(configuration, "Ruteo:ToleranciaMetros", 15),
        MaxAjusteMetros = ReadPositive(configuration, "Ruteo:MaxAjusteMetros", 250),
        IntervaloRecarga = TimeSpan.FromSeconds(ReadPositive(configuration, "Ruteo:IntervaloRecargaSegundos", 60)),
        MaxTramosPorConsulta = int.TryParse(configuration["Ruteo:MaxTramosPorConsulta"], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var max) && max is >= 1 and <= 5000 ? max : 200
    };

    private static double ReadPositive(IConfiguration configuration, string key, double fallback) =>
        double.TryParse(configuration[key], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : fallback;
}

/// <summary>The current row of <c>dbo.ArchivosGrafo</c> (<c>Vigente = 1</c>) with the OSM date of its snapshot.</summary>
public sealed record ArchivoGrafoVigente(
    int IdArchivoGrafo,
    int IdInstantanea,
    int VersionFormato,
    string VersionMotor,
    string Ruta,
    long TamanoBytes,
    string Suma,
    DateTimeOffset FechaInstantaneaOsm,
    DateTimeOffset FechaGeneracion);

/// <summary>Where the API learns which graph file is current (SQL: <c>ArchivosGrafo</c> + <c>InstantaneasOsm</c>).</summary>
public interface IArchivoGrafoVigenteSource
{
    Task<ArchivoGrafoVigente?> ObtenerAsync(CancellationToken cancellationToken);
}

/// <summary>A row of <c>dbo.RestriccionesTramo</c>. <see cref="Factor"/> is in thousandths (only for Penalizacion).</summary>
public sealed record RestriccionTramo(
    long IdRestriccion,
    long IdTramo,
    int IdInstantanea,
    Guid? IdIncidente,
    RestrictionKind Tipo,
    uint? Factor,
    DateTimeOffset Desde,
    DateTimeOffset? Hasta,
    bool Activa)
{
    /// <summary>In force at <paramref name="t"/>: active and <c>Desde ≤ t &lt; Hasta</c> (no Hasta = until expired).</summary>
    public bool VigenteEn(DateTimeOffset t) => Activa && Desde <= t && (Hasta is null || t < Hasta.Value);

    public Restriction ParaMotor() => new(
        IdTramo,
        Tipo,
        Tipo == RestrictionKind.Penalizacion ? Factor ?? 1000 : 0,
        Desde.ToUnixTimeSeconds(),
        Hasta?.ToUnixTimeSeconds() ?? long.MaxValue);
}

/// <summary>A restriction to add (T12 calls this from incident validation).</summary>
public sealed record NuevaRestriccion(long IdTramo, RestrictionKind Tipo, uint? Factor, DateTimeOffset Desde, DateTimeOffset? Hasta, Guid? IdIncidente = null);

/// <summary>Storage of <c>dbo.RestriccionesTramo</c>.</summary>
public interface IRestriccionRepository
{
    /// <summary>Active restrictions of the snapshot that have not ended at <paramref name="desde"/> (including future ones).</summary>
    Task<IReadOnlyList<RestriccionTramo>> ListarActivasAsync(int idInstantanea, DateTimeOffset desde, CancellationToken cancellationToken);

    Task<RestriccionTramo> InsertarAsync(int idInstantanea, NuevaRestriccion restriccion, DateTimeOffset ahora, CancellationToken cancellationToken);

    /// <summary>Marks the restriction inactive (<c>Activa = 0</c>, <c>FechaBaja</c>); false if it does not exist or was already inactive.</summary>
    Task<bool> ExpirarAsync(long idRestriccion, DateTimeOffset ahora, CancellationToken cancellationToken);

    /// <summary>Every restriction of an incident, of any snapshot, active or not (T12).</summary>
    Task<IReadOnlyList<RestriccionTramo>> ListarDeIncidenteAsync(Guid idIncidente, CancellationToken cancellationToken);

    /// <summary>
    /// Active restrictions that have not ended at <paramref name="ahora"/> and belong to a snapshot other than
    /// <paramref name="idInstantanea"/>: the ones a graph reload could not re-map (L22). The API does not apply them.
    /// </summary>
    Task<IReadOnlyList<RestriccionTramo>> ListarSinRemapearAsync(int idInstantanea, DateTimeOffset ahora, CancellationToken cancellationToken);
}

/// <summary>
/// A row of <c>dbo.RutasSolicitadas</c> (D37): no account and no exact coordinates, only the H3 resolution-7 cell of
/// the origin.
/// </summary>
public sealed record RutaSolicitada(DateTimeOffset Fecha, string Canal, string Motor, string Resultado, long? CeldaH3Origen);

public interface IRutasSolicitadasRepository
{
    Task RegistrarAsync(RutaSolicitada ruta, CancellationToken cancellationToken);
}

/// <summary>H3 index of a WGS84 point.</summary>
public interface IH3Indexer
{
    ulong? Cell(double lat, double lon, byte resolution);
}

/// <summary>
/// H3 cell from alerta-core (<c>alerta_h3_cell</c>, h3o), the same H3 the engine uses for accessibility, so the API,
/// the browser and Android agree on every cell. Invalid coordinates or resolution give no cell instead of failing the request.
/// </summary>
public sealed class NativeH3Indexer : IH3Indexer
{
    public ulong? Cell(double lat, double lon, byte resolution)
    {
        try
        {
            return AlertaCore.AlertaH3.Cell(lat, lon, resolution);
        }
        catch (AlertaCore.AlertaException)
        {
            return null;
        }
    }
}

public static class CanalesRuta
{
    public const string App = "App";
    public const string Web = "Web";
    public static string? Normalizar(string? canal) =>
        string.Equals(canal?.Trim(), App, StringComparison.OrdinalIgnoreCase) ? App
        : string.Equals(canal?.Trim(), Web, StringComparison.OrdinalIgnoreCase) ? Web
        : null;
}

public static class MotoresRuta
{
    public const string Osrm = "osrm";
    public const string Grafo = "grafo";
}

public static class ResultadosRuta
{
    public const string Ruta = "Ruta";
    public const string SinRuta = "SinRuta";
    public const string FueraDeRed = "FueraDeRed";
    /// <summary>S32, C8: answered as 409 problem+json; recorded in <c>dbo.RutasSolicitadas</c> (script 28).</summary>
    public const string SinRutaSegura = "SinRutaSegura";
}
