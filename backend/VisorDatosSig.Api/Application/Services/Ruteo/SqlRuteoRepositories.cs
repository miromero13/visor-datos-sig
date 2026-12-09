using System.Data;
using AlertaCore;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

internal static class SqlRuteo
{
    public static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    public static bool Configurado(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration.GetConnectionString("MigrationDb"));
}

/// <summary>Current graph file from <c>ArchivosGrafo</c> (Vigente = 1) joined with <c>InstantaneasOsm</c> (scripts 11).</summary>
public sealed class SqlArchivoGrafoVigenteSource(IConfiguration configuration) : IArchivoGrafoVigenteSource
{
    public async Task<ArchivoGrafoVigente?> ObtenerAsync(CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return null;
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT TOP (1) a.IdArchivoGrafo, a.IdInstantanea, a.VersionFormato, a.VersionMotor, a.Ruta, a.TamanoBytes, a.Suma,
                   i.FechaExtracto, a.FechaGeneracion
            FROM dbo.ArchivosGrafo a
            INNER JOIN dbo.InstantaneasOsm i ON i.IdInstantanea = a.IdInstantanea
            WHERE a.Vigente = 1
            ORDER BY a.IdArchivoGrafo DESC;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new ArchivoGrafoVigente(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetInt32(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetInt64(5),
            reader.GetString(6).Trim(),
            SqlRuteo.Utc(reader.GetDateTime(7)),
            SqlRuteo.Utc(reader.GetDateTime(8)));
    }
}

/// <summary><c>dbo.RestriccionesTramo</c> (script 12).</summary>
public sealed class SqlRestriccionRepository(IConfiguration configuration) : IRestriccionRepository
{
    private const string Columnas = "IdRestriccion, IdTramo, IdInstantanea, IdIncidente, Tipo, Factor, Desde, Hasta, Activa";

    public async Task<IReadOnlyList<RestriccionTramo>> ListarActivasAsync(int idInstantanea, DateTimeOffset desde, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {Columnas}
            FROM dbo.RestriccionesTramo
            WHERE IdInstantanea = @instantanea AND Activa = 1 AND (Hasta IS NULL OR Hasta > @desde)
            ORDER BY IdRestriccion;
            """;
        command.Parameters.Add("@instantanea", SqlDbType.Int).Value = idInstantanea;
        command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
        var result = new List<RestriccionTramo>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(Leer(reader));
        return result;
    }

    public async Task<RestriccionTramo> InsertarAsync(int idInstantanea, NuevaRestriccion restriccion, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT dbo.RestriccionesTramo (IdInstantanea, IdTramo, IdIncidente, Tipo, Factor, Desde, Hasta, Activa, FechaRegistro)
            OUTPUT INSERTED.IdRestriccion, INSERTED.IdTramo, INSERTED.IdInstantanea, INSERTED.IdIncidente, INSERTED.Tipo,
                   INSERTED.Factor, INSERTED.Desde, INSERTED.Hasta, INSERTED.Activa
            VALUES (@instantanea, @tramo, @incidente, @tipo, @factor, @desde, @hasta, 1, @ahora);
            """;
        command.Parameters.Add("@instantanea", SqlDbType.Int).Value = idInstantanea;
        command.Parameters.Add("@tramo", SqlDbType.BigInt).Value = restriccion.IdTramo;
        command.Parameters.Add("@incidente", SqlDbType.UniqueIdentifier).Value = (object?)restriccion.IdIncidente ?? DBNull.Value;
        command.Parameters.Add("@tipo", SqlDbType.VarChar, 12).Value = restriccion.Tipo.ToString();
        command.Parameters.Add("@factor", SqlDbType.Int).Value = restriccion.Factor is { } factor ? (int)factor : DBNull.Value;
        command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = TruncarSegundos(restriccion.Desde);
        command.Parameters.Add("@hasta", SqlDbType.DateTime2).Value = restriccion.Hasta is { } hasta ? TruncarSegundos(hasta) : DBNull.Value;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) throw new InvalidOperationException("La restricción no se registró.");
        return Leer(reader);
    }

    public async Task<bool> ExpirarAsync(long idRestriccion, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.RestriccionesTramo SET Activa = 0, FechaBaja = @ahora WHERE IdRestriccion = @id AND Activa = 1;";
        command.Parameters.Add("@id", SqlDbType.BigInt).Value = idRestriccion;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<IReadOnlyList<RestriccionTramo>> ListarDeIncidenteAsync(Guid idIncidente, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columnas} FROM dbo.RestriccionesTramo WHERE IdIncidente = @incidente ORDER BY IdRestriccion;";
        command.Parameters.Add("@incidente", SqlDbType.UniqueIdentifier).Value = idIncidente;
        return await LeerTodas(command, cancellationToken);
    }

    public async Task<IReadOnlyList<RestriccionTramo>> ListarSinRemapearAsync(int idInstantanea, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return [];
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {Columnas}
            FROM dbo.RestriccionesTramo
            WHERE IdInstantanea <> @instantanea AND Activa = 1 AND (Hasta IS NULL OR Hasta > @ahora)
            ORDER BY IdRestriccion;
            """;
        command.Parameters.Add("@instantanea", SqlDbType.Int).Value = idInstantanea;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        return await LeerTodas(command, cancellationToken);
    }

    private static async Task<IReadOnlyList<RestriccionTramo>> LeerTodas(SqlCommand command, CancellationToken cancellationToken)
    {
        var result = new List<RestriccionTramo>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(Leer(reader));
        return result;
    }

    /// <summary>Desde/Hasta are DATETIME2(0): whole seconds, like the engine (Unix seconds).</summary>
    private static DateTime TruncarSegundos(DateTimeOffset value) =>
        DateTimeOffset.FromUnixTimeSeconds(value.ToUnixTimeSeconds()).UtcDateTime;

    private static RestriccionTramo Leer(SqlDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetInt64(1),
        reader.GetInt32(2),
        reader.IsDBNull(3) ? null : reader.GetGuid(3),
        Enum.Parse<RestrictionKind>(reader.GetString(4)),
        reader.IsDBNull(5) ? null : (uint)reader.GetInt32(5),
        SqlRuteo.Utc(reader.GetDateTime(6)),
        reader.IsDBNull(7) ? null : SqlRuteo.Utc(reader.GetDateTime(7)),
        reader.GetBoolean(8));
}

/// <summary><c>dbo.RutasSolicitadas</c> (script 12, D37): canal, motor, resultado and the H3 cell of the origin only.</summary>
public sealed class SqlRutasSolicitadasRepository(IConfiguration configuration) : IRutasSolicitadasRepository
{
    public async Task RegistrarAsync(RutaSolicitada ruta, CancellationToken cancellationToken)
    {
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT dbo.RutasSolicitadas (Fecha, Canal, Motor, Resultado, CeldaH3Origen) VALUES (@fecha, @canal, @motor, @resultado, @celda);";
        command.Parameters.Add("@fecha", SqlDbType.DateTime2).Value = ruta.Fecha.UtcDateTime;
        command.Parameters.Add("@canal", SqlDbType.VarChar, 3).Value = ruta.Canal;
        command.Parameters.Add("@motor", SqlDbType.VarChar, 5).Value = ruta.Motor;
        command.Parameters.Add("@resultado", SqlDbType.VarChar, 10).Value = ruta.Resultado;
        command.Parameters.Add("@celda", SqlDbType.BigInt).Value = (object?)ruta.CeldaH3Origen ?? DBNull.Value;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
