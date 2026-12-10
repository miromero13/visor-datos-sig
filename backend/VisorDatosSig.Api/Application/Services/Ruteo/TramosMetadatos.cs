using System.Data;
using System.Text.Json;

namespace VisorDatosSig.Api;

/// <summary><see cref="Barrio"/>: nearest OSM place of the snapshot within <see cref="BarriosOsm.MaxDistanciaM"/>, else null.</summary>
internal sealed record TramoMetadatos(string? Nombre, string? Clase, double? LongitudM, decimal? IndiceSusceptibilidad, string? ClaseSusceptibilidad, string? Barrio = null);

internal interface ITramoMetadatosRepository
{
    Task<IReadOnlyDictionary<long, TramoMetadatos>> LeerAsync(ArchivoGrafoVigente archivo, IReadOnlyList<long> ids, CancellationToken cancellationToken);
}

internal static class TramosMetadatos
{
    /// <summary>Legacy geometry reads remain available when enrichment is temporarily unavailable.</summary>
    public static async Task<IReadOnlyDictionary<long, TramoMetadatos>?> LeerOpcionalesAsync(
        ITramoMetadatosRepository repositorio, GrafoCargado? grafo, IReadOnlyList<long> ids, ILogger logger, CancellationToken cancellationToken)
    {
        if (grafo is null || ids.Count == 0) return null;
        try { return await repositorio.LeerAsync(grafo.Archivo, ids, cancellationToken); }
        catch (Exception exception) when (exception is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "AlertaTramos: no se pudieron enriquecer los tramos de la instantánea {IdInstantanea}.", grafo.Archivo.IdInstantanea);
            return null;
        }
    }
}

/// <summary>Reads metadata in one batch, for the file captured by the caller, never for ids alone.</summary>
internal sealed class SqlTramoMetadatosRepository(IConfiguration configuration) : ITramoMetadatosRepository
{
    /// <summary>
    /// The loader replaces rows when rebuilding the same extract. A retired file is safe only if its snapshot has no
    /// other build registered. With <c>HOLDLOCK</c> on <c>a</c>, the file check and the rows read cannot straddle the
    /// loader's transaction. Uses <c>@archivo</c>, <c>@instantanea</c> and <c>@suma</c> (<see cref="ParametrosArchivo"/>).
    /// </summary>
    internal const string ArchivoVigente = """
        a.IdArchivoGrafo = @archivo AND a.IdInstantanea = @instantanea AND a.Suma = @suma
          AND (a.Vigente = 1 OR NOT EXISTS (
              SELECT 1 FROM dbo.ArchivosGrafo otro WITH (HOLDLOCK)
              WHERE otro.IdInstantanea = a.IdInstantanea AND otro.IdArchivoGrafo <> a.IdArchivoGrafo))
        """;

    internal static void ParametrosArchivo(Microsoft.Data.SqlClient.SqlCommand command, ArchivoGrafoVigente archivo)
    {
        command.Parameters.Add("@instantanea", SqlDbType.Int).Value = archivo.IdInstantanea;
        command.Parameters.Add("@archivo", SqlDbType.Int).Value = archivo.IdArchivoGrafo;
        command.Parameters.Add("@suma", SqlDbType.Char, 64).Value = archivo.Suma.Trim();
    }

    public async Task<IReadOnlyDictionary<long, TramoMetadatos>> LeerAsync(ArchivoGrafoVigente archivo, IReadOnlyList<long> ids, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new Dictionary<long, TramoMetadatos>();
        if (ids.Count == 0 || !SqlRuteo.Configurado(configuration)) return result;

        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 5;
        // Hold read locks through the statement (see ArchivoVigente).
        command.CommandText = $"""
            SELECT t.IdTramo, t.Nombre, t.Clase, t.LongitudM, s.Indice, s.Clase, bo.Nombre
            FROM dbo.ArchivosGrafo a WITH (HOLDLOCK)
            JOIN dbo.RedVialTramos t WITH (HOLDLOCK) ON t.IdInstantanea = a.IdInstantanea
            JOIN OPENJSON(@ids) WITH (IdTramo BIGINT '$') i ON i.IdTramo = t.IdTramo
            LEFT JOIN dbo.SusceptibilidadTramo s
                   ON s.IdInstantanea = t.IdInstantanea AND s.IdTramo = t.IdTramo
                  AND s.VersionModelo = (SELECT TOP (1) v.VersionModelo FROM dbo.SusceptibilidadTramo v
                                         WHERE v.IdInstantanea = @instantanea ORDER BY v.FechaCarga DESC, v.VersionModelo DESC)
            OUTER APPLY ({BarriosOsm.Cercano("geography::STGeomFromWKB(t.Geom.STAsBinary(), 4326)", "t.Geom", "t.IdInstantanea")}) bo
            WHERE {ArchivoVigente};
            """;
        command.Parameters.Add("@ids", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(ids);
        ParametrosArchivo(command, archivo);
        BarriosOsm.Parametros(command);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(reader.GetInt64(0), new TramoMetadatos(
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.GetString(2),
                (double)reader.GetDecimal(3),
                reader.IsDBNull(4) ? null : reader.GetDecimal(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6)));
        return result;
    }
}
