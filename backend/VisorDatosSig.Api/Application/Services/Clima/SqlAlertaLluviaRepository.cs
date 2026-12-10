using System.Data;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

/// <summary>SQL Server storage for <c>dbo.UmbralesAlertaLluvia</c> and <c>dbo.AlertasLluvia</c> (script 19).</summary>
public sealed class SqlAlertaLluviaRepository(IConfiguration configuration) : IAlertaLluviaRepository
{
    private async Task<SqlConnection> AbrirAsync(CancellationToken cancellationToken)
    {
        var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    public async Task<IReadOnlyList<UmbralAlertaLluvia>> ListarUmbralesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Nivel, Orden, UmbralMm, VentanaHoras, Fuente, FechaCalibracion, ActualizadoPor, FechaActualizacion
            FROM dbo.UmbralesAlertaLluvia
            ORDER BY Orden;
            """;
        var result = new List<UmbralAlertaLluvia>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new UmbralAlertaLluvia(
                reader.GetString(0),
                reader.GetByte(1),
                reader.IsDBNull(2) ? null : reader.GetDecimal(2),
                reader.GetByte(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : DateOnly.FromDateTime(reader.GetDateTime(5)),
                reader.IsDBNull(6) ? null : reader.GetGuid(6),
                reader.IsDBNull(7) ? null : SqlRuteo.Utc(reader.GetDateTime(7))));
        return result;
    }

    public async Task GuardarUmbralesAsync(IReadOnlyList<UmbralAlertaLluvia> umbrales, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        try
        {
            foreach (var u in umbrales)
            {
                await using var command = connection.CreateCommand();
                command.Transaction = tx;
                command.CommandText = """
                    UPDATE dbo.UmbralesAlertaLluvia
                    SET UmbralMm = @umbral, VentanaHoras = @ventana, Fuente = @fuente,
                        FechaCalibracion = @fechaCal, ActualizadoPor = @actualizadoPor, FechaActualizacion = @fechaAct
                    WHERE Nivel = @nivel;
                    """;
                command.Parameters.Add("@nivel", SqlDbType.VarChar, 20).Value = u.Nivel;
                var pUmbral = command.Parameters.Add("@umbral", SqlDbType.Decimal);
                pUmbral.Precision = 8; pUmbral.Scale = 2;
                pUmbral.Value = u.UmbralMm is { } m ? m : DBNull.Value;
                command.Parameters.Add("@ventana", SqlDbType.TinyInt).Value = u.VentanaHoras;
                command.Parameters.Add("@fuente", SqlDbType.NVarChar, AlertaLluviaOptions.MaxFuente).Value = (object?)u.Fuente ?? DBNull.Value;
                command.Parameters.Add("@fechaCal", SqlDbType.Date).Value = u.FechaCalibracion is { } fc ? fc.ToDateTime(TimeOnly.MinValue) : DBNull.Value;
                command.Parameters.Add("@actualizadoPor", SqlDbType.UniqueIdentifier).Value = u.ActualizadoPor is { } ap ? ap : DBNull.Value;
                command.Parameters.Add("@fechaAct", SqlDbType.DateTime2).Value = u.FechaActualizacion is { } fa ? fa.UtcDateTime : DBNull.Value;
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            await tx.CommitAsync(cancellationToken);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<AlertaLluvia?> ObtenerUltimaAsync(CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT TOP (1) IdAlerta, FechaPronostico, Fuente, LluviaObservadaMm, PrecipitacionMm, PrecipitacionMaxHorariaMm,
                           Nivel, Umbral, FuenteUmbral, VigenteDesde, VigenteHasta
            FROM dbo.AlertasLluvia
            ORDER BY FechaPronostico DESC, IdAlerta DESC;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new AlertaLluvia(
            reader.GetInt32(0),
            SqlRuteo.Utc(reader.GetDateTime(1)),
            reader.GetString(2),
            reader.GetDecimal(3),
            reader.GetDecimal(4),
            reader.GetDecimal(5),
            reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetDecimal(7),
            reader.IsDBNull(8) ? null : reader.GetString(8),
            SqlRuteo.Utc(reader.GetDateTime(9)),
            SqlRuteo.Utc(reader.GetDateTime(10)));
    }

    public async Task<AlertaLluvia> InsertarAlertaAsync(AlertaLluvia alerta, CancellationToken cancellationToken)
    {
        await using var connection = await AbrirAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT dbo.AlertasLluvia (FechaPronostico, Fuente, LluviaObservadaMm, PrecipitacionMm, PrecipitacionMaxHorariaMm,
                                      Nivel, Umbral, FuenteUmbral, VigenteDesde, VigenteHasta)
            OUTPUT INSERTED.IdAlerta
            VALUES (@fecha, @fuente, @obs, @prec, @maxH, @nivel, @umbral, @fuenteUmbral, @desde, @hasta);
            """;
        command.Parameters.Add("@fecha", SqlDbType.DateTime2).Value = alerta.FechaPronostico.UtcDateTime;
        command.Parameters.Add("@fuente", SqlDbType.NVarChar, 300).Value = alerta.Fuente;
        AddDecimal(command, "@obs", alerta.LluviaObservadaMm);
        AddDecimal(command, "@prec", alerta.PrecipitacionMm);
        AddDecimal(command, "@maxH", alerta.PrecipitacionMaxHorariaMm);
        command.Parameters.Add("@nivel", SqlDbType.VarChar, 25).Value = alerta.Nivel;
        AddNullableDecimal(command, "@umbral", alerta.Umbral);
        command.Parameters.Add("@fuenteUmbral", SqlDbType.NVarChar, AlertaLluviaOptions.MaxFuente).Value = (object?)alerta.FuenteUmbral ?? DBNull.Value;
        command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = alerta.VigenteDesde.UtcDateTime;
        command.Parameters.Add("@hasta", SqlDbType.DateTime2).Value = alerta.VigenteHasta.UtcDateTime;
        var id = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        return alerta with { IdAlerta = id };
    }

    private static void AddDecimal(SqlCommand command, string name, decimal value)
    {
        var p = command.Parameters.Add(name, SqlDbType.Decimal);
        p.Precision = 8; p.Scale = 2; p.Value = value;
    }

    private static void AddNullableDecimal(SqlCommand command, string name, decimal? value)
    {
        var p = command.Parameters.Add(name, SqlDbType.Decimal);
        p.Precision = 8; p.Scale = 2; p.Value = value is { } v ? v : DBNull.Value;
    }
}

/// <summary>Reads drainage channels/drains/ditches from <c>dbo.RedDrenaje</c> (script 11).</summary>
public sealed class SqlRedDrenajeRepository(IConfiguration configuration) : IRedDrenajeRepository
{
    public async Task<IReadOnlyList<ElementoDrenaje>> ListarAsync(CancellationToken cancellationToken)
    {
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        // Representative point of each drainage line/point (STPointN(midpoint) for lines, STStartPoint fallback).
        command.CommandText = """
            SELECT IdDrenaje, Tipo, Nombre,
                   CASE WHEN Geom.STNumPoints() >= 2 THEN Geom.STPointN((Geom.STNumPoints() + 1) / 2).STY ELSE Geom.STY END AS Lat,
                   CASE WHEN Geom.STNumPoints() >= 2 THEN Geom.STPointN((Geom.STNumPoints() + 1) / 2).STX ELSE Geom.STX END AS Lon
            FROM dbo.RedDrenaje
            WHERE Geom IS NOT NULL;
            """;
        var result = new List<ElementoDrenaje>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            if (!reader.IsDBNull(3) && !reader.IsDBNull(4))
                result.Add(new ElementoDrenaje(reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetDouble(3), reader.GetDouble(4)));
        return result;
    }
}

/// <summary>
/// SQL Server storage of <c>dbo.LluviaHoraria</c> (script 23, S30 C4): one row per hour; a later poll replaces the value
/// and the observed flag of that hour. Without a connection string nothing is stored and nothing is read.
/// </summary>
public sealed class SqlLluviaHorariaRepository(IConfiguration configuration) : ILluviaHorariaRepository
{
    public async Task GuardarAsync(DateTimeOffset leidaEn, IReadOnlyList<HoraLluvia> horas, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration) || horas.Count == 0) return;
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var tx = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        try
        {
            foreach (var h in horas)
            {
                await using var command = connection.CreateCommand();
                command.Transaction = tx;
                command.CommandText = """
                    UPDATE dbo.LluviaHoraria WITH (UPDLOCK, HOLDLOCK)
                    SET PrecipitacionMm = @mm, Observada = @observada, LeidaEn = @leida
                    WHERE Hora = @hora;
                    IF @@ROWCOUNT = 0
                        INSERT dbo.LluviaHoraria (Hora, PrecipitacionMm, Observada, LeidaEn) VALUES (@hora, @mm, @observada, @leida);
                    """;
                command.Parameters.Add("@hora", SqlDbType.DateTime2).Value = h.Hora.UtcDateTime;
                var mm = command.Parameters.Add("@mm", SqlDbType.Decimal);
                mm.Precision = 8; mm.Scale = 2; mm.Value = h.PrecipitacionMm;
                command.Parameters.Add("@observada", SqlDbType.Bit).Value = h.Observada;
                command.Parameters.Add("@leida", SqlDbType.DateTime2).Value = leidaEn.UtcDateTime;
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            await tx.CommitAsync(cancellationToken);
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task<SerieLluvia> ListarAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return new SerieLluvia(null, []);
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT MAX(LeidaEn) FROM dbo.LluviaHoraria;
            SELECT Hora, PrecipitacionMm, Observada FROM dbo.LluviaHoraria WHERE Hora >= @desde AND Hora <= @hasta ORDER BY Hora;
            """;
        command.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
        command.Parameters.Add("@hasta", SqlDbType.DateTime2).Value = hasta.UtcDateTime;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        DateTimeOffset? ultima = reader.IsDBNull(0) ? null : SqlRuteo.Utc(reader.GetDateTime(0));
        await reader.NextResultAsync(cancellationToken);
        var horas = new List<HoraLluvia>();
        while (await reader.ReadAsync(cancellationToken))
            horas.Add(new HoraLluvia(SqlRuteo.Utc(reader.GetDateTime(0)), reader.GetDecimal(1), reader.GetBoolean(2)));
        return new SerieLluvia(ultima, horas);
    }

    public async Task<int> BorrarAnterioresAsync(DateTimeOffset antes, CancellationToken cancellationToken)
    {
        if (!SqlRuteo.Configurado(configuration)) return 0;
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM dbo.LluviaHoraria WHERE Hora < @antes;";
        command.Parameters.Add("@antes", SqlDbType.DateTime2).Value = antes.UtcDateTime;
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
