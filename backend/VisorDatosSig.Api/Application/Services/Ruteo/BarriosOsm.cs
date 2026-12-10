using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

/// <summary>
/// OSM neighbourhood (T64, D5): the nearest <c>place=suburb/neighbourhood/quarter</c> node of <c>dbo.BarriosOsm</c>
/// (script 26) loaded for the same snapshot as the graph file in memory, within <see cref="MaxDistanciaM"/>.
/// </summary>
internal interface IBarrioOsmRepository
{
    /// <summary>One name or null per point, in the same order. Null when there is no load for the snapshot or no place in range.</summary>
    Task<IReadOnlyList<string?>> LeerAsync(ArchivoGrafoVigente archivo, IReadOnlyList<(double Lat, double Lon)> puntos, CancellationToken cancellationToken);
}

internal static class BarriosOsm
{
    /// <summary>Farthest place node (geodesic meters) still taken as the neighbourhood of a segment or report.</summary>
    public const double MaxDistanciaM = 1500;

    /// <summary>
    /// Cheap planar prefilter in degrees (SRID 4326 geometry) before the geodesic distance: two points within
    /// <see cref="MaxDistanciaM"/> are never farther apart than this up to 60° of latitude (1500 / (110 574 · cos 60°)).
    /// </summary>
    public const double PrefiltroGrados = 0.0272;

    /// <summary>
    /// The nearest place to the geography <c>{0}</c>, for the planar geometry <c>{1}</c>, of snapshot <c>{2}</c>.
    /// Ties go to the lower <c>OsmId</c>. Without rows for the snapshot (no load) it yields nothing.
    /// </summary>
    public static string Cercano(string geografia, string geometria, string instantanea) => $"""
        SELECT TOP (1) b.Nombre
        FROM dbo.BarriosOsm b WITH (HOLDLOCK)
        CROSS APPLY (SELECT geography::Point(b.Geom.STY, b.Geom.STX, 4326).STDistance({geografia}) AS D) d
        WHERE b.IdInstantanea = {instantanea} AND b.Geom.STDistance({geometria}) <= @prefiltroBarrio AND d.D <= @maxBarrioM
        ORDER BY d.D, b.OsmId
        """;

    public static void Parametros(SqlCommand command)
    {
        command.Parameters.Add("@prefiltroBarrio", SqlDbType.Float).Value = PrefiltroGrados;
        command.Parameters.Add("@maxBarrioM", SqlDbType.Float).Value = MaxDistanciaM;
    }

    /// <summary>Null without a graph or when the read fails (logged); the caller then answers <c>barrio: null</c>.</summary>
    public static async Task<IReadOnlyList<string?>?> LeerOpcionalesAsync(
        IBarrioOsmRepository repositorio, GrafoCargado? grafo, IReadOnlyList<(double Lat, double Lon)> puntos, ILogger logger, CancellationToken cancellationToken)
    {
        if (grafo is null || puntos.Count == 0) return null;
        try
        {
            var nombres = await repositorio.LeerAsync(grafo.Archivo, puntos, cancellationToken);
            return nombres.Count == puntos.Count ? nombres : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "AlertaBarrios: no se pudieron leer los barrios de la instantánea {IdInstantanea}.", grafo.Archivo.IdInstantanea);
            return null;
        }
    }
}

/// <summary>One batch per request, for the graph file captured by the caller (same guard as the segment metadata).</summary>
internal sealed class SqlBarrioOsmRepository(IConfiguration configuration) : IBarrioOsmRepository
{
    public async Task<IReadOnlyList<string?>> LeerAsync(ArchivoGrafoVigente archivo, IReadOnlyList<(double Lat, double Lon)> puntos, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new string?[puntos.Count];
        if (puntos.Count == 0 || !SqlRuteo.Configurado(configuration)) return result;

        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 5;
        command.CommandText = $"""
            SELECT p.I, bo.Nombre
            FROM OPENJSON(@puntos) WITH (I INT '$.i', Lat FLOAT '$.lat', Lon FLOAT '$.lon') p
            JOIN dbo.ArchivosGrafo a WITH (HOLDLOCK) ON {SqlTramoMetadatosRepository.ArchivoVigente}
            CROSS APPLY ({BarriosOsm.Cercano("geography::Point(p.Lat, p.Lon, 4326)", "geometry::Point(p.Lon, p.Lat, 4326)", "a.IdInstantanea")}) bo;
            """;
        command.Parameters.Add("@puntos", SqlDbType.NVarChar, -1).Value =
            JsonSerializer.Serialize(puntos.Select((p, i) => new { i, lat = p.Lat, lon = p.Lon }));
        SqlTramoMetadatosRepository.ParametrosArchivo(command, archivo);
        BarriosOsm.Parametros(command);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result[reader.GetInt32(0)] = reader.GetString(1);
        return result;
    }
}
