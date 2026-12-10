using System.Data;
using System.Globalization;
using System.Text;

namespace VisorDatosSig.Api;

/// <summary>
/// A segment found by name (S30 C2). <see cref="DistanciaM"/> is null without a reference point; <see cref="Barrio"/> is
/// the nearest OSM place of the snapshot within <see cref="BarriosOsm.MaxDistanciaM"/> (T64), else null.
/// </summary>
public sealed record TramoEncontrado(
    long IdTramo,
    string Nombre,
    string Clase,
    double LongitudM,
    double? DistanciaM,
    decimal? IndiceSusceptibilidad,
    string? ClaseSusceptibilidad,
    string? Barrio = null);

/// <summary>Search of segments of the snapshot <see cref="IdInstantanea"/> whose name contains every word.</summary>
public sealed record ConsultaTramos(int IdInstantanea, IReadOnlyList<string> Palabras, double? Lat, double? Lon, int Limite);

/// <summary>Street-name search over <c>dbo.RedVialTramos</c> (script 11) with the latest susceptibility (script 18).</summary>
public interface ITramoBusquedaRepository
{
    /// <summary>At most <see cref="ConsultaTramos.Limite"/> segments, closest first when a point is given, else by name.</summary>
    Task<IReadOnlyList<TramoEncontrado>> BuscarAsync(ConsultaTramos consulta, CancellationToken cancellationToken);
}

/// <summary>Rules of <c>GET /api/tramos/buscar</c> (S30 C2): words, accent-insensitive matching, limits and susceptibility levels.</summary>
public static class BusquedaTramos
{
    public const int MinCaracteres = 2;
    public const int LimitePorDefecto = 8;
    public const int LimiteMaximo = 20;

    /// <summary>Lower case without accents (NFD without combining marks; ñ becomes n).</summary>
    public static string SinAcentos(string texto)
    {
        var builder = new StringBuilder(texto.Length);
        foreach (var c in texto.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) builder.Append(c);
        return builder.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    /// <summary>Most words of a query that are used (the rest is ignored).</summary>
    public const int MaxPalabras = 10;

    /// <summary>The distinct words of the query, lower case and without accents, in order (at most <see cref="MaxPalabras"/>).</summary>
    public static IReadOnlyList<string> Palabras(string? q) =>
        SinAcentos(q ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().Take(MaxPalabras).ToList();

    /// <summary>True when <paramref name="nombre"/> contains every word (case and accent insensitive).</summary>
    public static bool Coincide(string? nombre, IReadOnlyList<string> palabras)
    {
        if (string.IsNullOrWhiteSpace(nombre) || palabras.Count == 0) return false;
        var normalizado = SinAcentos(nombre);
        return palabras.All(p => normalizado.Contains(p, StringComparison.Ordinal));
    }

    /// <summary>A <c>LIKE</c> pattern that contains the word, with the SQL Server wildcards <c>[ % _</c> escaped.</summary>
    public static string PatronLike(string palabra) =>
        "%" + palabra.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";

    /// <summary>Muy alta/Alta → alta, Media → media, Baja/Muy baja → baja; null without susceptibility.</summary>
    public static string? Nivel(string? clase) => clase switch
    {
        "Muy alta" or "Alta" => "alta",
        "Media" => "media",
        "Baja" or "Muy baja" => "baja",
        _ => null
    };

    /// <summary>8 by default, from 1 to 20.</summary>
    public static int Limite(int? limite) => limite is { } l ? Math.Clamp(l, 1, LimiteMaximo) : LimitePorDefecto;
}

/// <summary>
/// SQL Server search of <c>GET /api/tramos/buscar</c>: <c>Nombre COLLATE Latin1_General_CI_AI LIKE</c> each word, distance
/// in meters on the geography of the segment, and the latest model version of <c>SusceptibilidadTramo</c>.
/// </summary>
public sealed class SqlTramoBusquedaRepository(IConfiguration configuration) : ITramoBusquedaRepository
{
    public async Task<IReadOnlyList<TramoEncontrado>> BuscarAsync(ConsultaTramos consulta, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration) || consulta.Palabras.Count == 0) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        var condiciones = string.Join(" AND ", consulta.Palabras.Select((_, i) => $"t.Nombre COLLATE Latin1_General_CI_AI LIKE @p{i} COLLATE Latin1_General_CI_AI"));
        command.CommandText = $"""
            SELECT TOP (@limite) t.IdTramo, t.Nombre, t.Clase, t.LongitudM,
                   CASE WHEN @lat IS NULL OR @lon IS NULL THEN NULL
                        ELSE geography::STGeomFromWKB(t.Geom.STAsBinary(), 4326).STDistance(geography::Point(@lat, @lon, 4326)) END AS DistanciaM,
                   s.Indice, s.Clase, bo.Nombre
            FROM dbo.RedVialTramos t
            LEFT JOIN dbo.SusceptibilidadTramo s
                   ON s.IdInstantanea = t.IdInstantanea AND s.IdTramo = t.IdTramo
                  AND s.VersionModelo = (SELECT TOP (1) v.VersionModelo FROM dbo.SusceptibilidadTramo v
                                         WHERE v.IdInstantanea = @instantanea ORDER BY v.FechaCarga DESC, v.VersionModelo DESC)
            OUTER APPLY ({BarriosOsm.Cercano("geography::STGeomFromWKB(t.Geom.STAsBinary(), 4326)", "t.Geom", "t.IdInstantanea")}) bo
            WHERE t.IdInstantanea = @instantanea AND t.Nombre IS NOT NULL AND {condiciones}
            ORDER BY DistanciaM, t.Nombre, t.IdTramo;
            """;
        command.Parameters.Add("@limite", SqlDbType.Int).Value = consulta.Limite;
        command.Parameters.Add("@instantanea", SqlDbType.Int).Value = consulta.IdInstantanea;
        command.Parameters.Add("@lat", SqlDbType.Float).Value = consulta.Lat is { } lat ? lat : DBNull.Value;
        command.Parameters.Add("@lon", SqlDbType.Float).Value = consulta.Lon is { } lon ? lon : DBNull.Value;
        BarriosOsm.Parametros(command);
        for (var i = 0; i < consulta.Palabras.Count; i++)
            command.Parameters.Add($"@p{i}", SqlDbType.NVarChar, 300).Value = BusquedaTramos.PatronLike(consulta.Palabras[i]);
        var result = new List<TramoEncontrado>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new TramoEncontrado(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                (double)reader.GetDecimal(3),
                reader.IsDBNull(4) ? null : reader.GetDouble(4),
                reader.IsDBNull(5) ? null : reader.GetDecimal(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7)));
        return result;
    }
}
