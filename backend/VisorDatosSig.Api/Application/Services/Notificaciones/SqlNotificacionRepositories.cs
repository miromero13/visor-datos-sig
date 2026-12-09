using System.Data;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

/// <summary>Shared helpers of the Etapa 8 SQL repositories (ConnectionStrings:MigrationDb).</summary>
internal static class SqlNotificaciones
{
    public static async Task<SqlConnection> AbrirAsync(IConfiguration configuration, CancellationToken cancellationToken)
    {
        var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    /// <summary>Adds <c>@{prefix}0..n</c> and returns <c>"@p0, @p1, ..."</c> for an IN list (callers keep it under 2 000 values).</summary>
    public static string Lista<T>(SqlCommand command, string prefix, IEnumerable<T> values, SqlDbType type)
    {
        var names = new List<string>();
        foreach (var value in values)
        {
            var name = $"@{prefix}{names.Count}";
            command.Parameters.Add(name, type).Value = value!;
            names.Add(name);
        }
        return string.Join(", ", names);
    }
}

/// <summary>Saved places in <c>dbo.LugaresGuardados</c> (script 13): <c>Geom</c> geometry POINT SRID 4326 (X = lon, Y = lat).</summary>
public sealed class SqlLugarRepository(IConfiguration configuration) : ILugarRepository
{
    private const string Columnas = "IdLugar, IdCuenta, Nombre, Geom.STY, Geom.STX, CeldaH3, RecibirAvisos, FechaAlta";

    public async Task<IReadOnlyList<LugarGuardado>> ListarDeCuentaAsync(Guid idCuenta, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columnas} FROM dbo.LugaresGuardados WHERE IdCuenta = @cuenta ORDER BY FechaAlta, IdLugar;";
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
        var result = new List<LugarGuardado>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new LugarGuardado(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetDouble(3), reader.GetDouble(4), reader.GetInt64(5), reader.GetBoolean(6), SqlRuteo.Utc(reader.GetDateTime(7))));
        return result;
    }

    public async Task<bool> AgregarAsync(LugarGuardado lugar, int maximo, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        // The count is read with UPDLOCK/HOLDLOCK so two concurrent saves cannot both pass the limit.
        command.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DECLARE @agregado BIT = 0;
            IF (SELECT COUNT(*) FROM dbo.LugaresGuardados WITH (UPDLOCK, HOLDLOCK) WHERE IdCuenta = @cuenta) < @maximo
            BEGIN
                INSERT dbo.LugaresGuardados (IdLugar, IdCuenta, Nombre, Geom, CeldaH3, RecibirAvisos, FechaAlta)
                VALUES (@id, @cuenta, @nombre, geometry::Point(@lon, @lat, 4326), @celda, @avisos, @fecha);
                SET @agregado = 1;
            END
            COMMIT TRANSACTION;
            SELECT @agregado;
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = lugar.IdLugar;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = lugar.IdCuenta;
        command.Parameters.Add("@nombre", SqlDbType.NVarChar, NotificacionOptions.MaxNombreLugar).Value = lugar.Nombre;
        command.Parameters.Add("@lat", SqlDbType.Float).Value = lugar.Lat;
        command.Parameters.Add("@lon", SqlDbType.Float).Value = lugar.Lon;
        command.Parameters.Add("@celda", SqlDbType.BigInt).Value = lugar.CeldaH3;
        command.Parameters.Add("@avisos", SqlDbType.Bit).Value = lugar.RecibirAvisos;
        command.Parameters.Add("@fecha", SqlDbType.DateTime2).Value = lugar.FechaAlta.UtcDateTime;
        command.Parameters.Add("@maximo", SqlDbType.Int).Value = maximo;
        return Convert.ToBoolean(await command.ExecuteScalarAsync(cancellationToken));
    }

    public async Task<bool> EliminarAsync(Guid idCuenta, Guid idLugar, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DELETE FROM dbo.SuscripcionesZona WHERE IdLugar = @id AND IdCuenta = @cuenta;
            DELETE FROM dbo.LugaresGuardados WHERE IdLugar = @id AND IdCuenta = @cuenta;
            DECLARE @borrados INT = @@ROWCOUNT;
            COMMIT TRANSACTION;
            SELECT @borrados;
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = idLugar;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) > 0;
    }

    public async Task<LugarGuardado?> ActualizarAsync(Guid idCuenta, Guid idLugar, string? nombre, bool? recibirAvisos, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE dbo.LugaresGuardados
            SET Nombre = COALESCE(@nombre, Nombre), RecibirAvisos = COALESCE(@avisos, RecibirAvisos)
            OUTPUT INSERTED.IdLugar, INSERTED.IdCuenta, INSERTED.Nombre, INSERTED.Geom.STY, INSERTED.Geom.STX, INSERTED.CeldaH3, INSERTED.RecibirAvisos, INSERTED.FechaAlta
            WHERE IdLugar = @id AND IdCuenta = @cuenta;
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = idLugar;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
        command.Parameters.Add("@nombre", SqlDbType.NVarChar, NotificacionOptions.MaxNombreLugar).Value = (object?)nombre ?? DBNull.Value;
        command.Parameters.Add("@avisos", SqlDbType.Bit).Value = recibirAvisos is { } avisos ? avisos : DBNull.Value;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new LugarGuardado(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetDouble(3), reader.GetDouble(4), reader.GetInt64(5), reader.GetBoolean(6), SqlRuteo.Utc(reader.GetDateTime(7)))
            : null;
    }

    public async Task<IReadOnlyList<Guid>> ListarCuentasConAvisosEnCeldasAsync(IReadOnlyCollection<long> celdas, CancellationToken cancellationToken)
    {
        if (celdas.Count == 0) return [];
        var result = new List<Guid>();
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        foreach (var lote in celdas.Distinct().Chunk(1000))
        {
            await using var command = connection.CreateCommand();
            var lista = SqlNotificaciones.Lista(command, "c", lote, SqlDbType.BigInt);
            command.CommandText = $"""
                SELECT DISTINCT l.IdCuenta
                FROM dbo.LugaresGuardados l JOIN dbo.Cuentas c ON c.IdCuenta = l.IdCuenta
                WHERE l.RecibirAvisos = 1 AND c.Estado = 'Activa' AND l.CeldaH3 IN ({lista});
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) result.Add(reader.GetGuid(0));
        }
        return result.Distinct().ToList();
    }
}

/// <summary>Push devices in <c>dbo.DispositivosPush</c> (script 13; <c>AvisosPendientes</c> from script 15).</summary>
public sealed class SqlDispositivoPushRepository(IConfiguration configuration) : IDispositivoPushRepository
{
    private const string Columnas = "d.IdDispositivo, d.IdCuenta, d.TokenFcm, d.Plataforma, d.FechaRegistro, d.UltimoUso, d.Activo, d.AvisosPendientes";

    private static DispositivoPush Leer(SqlDataReader r) => new(
        r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), SqlRuteo.Utc(r.GetDateTime(4)),
        r.IsDBNull(5) ? null : SqlRuteo.Utc(r.GetDateTime(5)), r.GetBoolean(6), r.GetBoolean(7));

    private static async Task<IReadOnlyList<DispositivoPush>> LeerTodosAsync(SqlCommand command, CancellationToken cancellationToken)
    {
        var result = new List<DispositivoPush>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(Leer(reader));
        return result;
    }

    public async Task<(DispositivoPush Dispositivo, bool Creado)> RegistrarAsync(Guid idCuenta, string token, string plataforma, bool avisosPendientes, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DECLARE @creado BIT = 0;
            DECLARE @id UNIQUEIDENTIFIER = (SELECT IdDispositivo FROM dbo.DispositivosPush WITH (UPDLOCK, HOLDLOCK) WHERE TokenFcm = @token);
            IF @id IS NULL
            BEGIN
                SET @id = @nuevo;
                INSERT dbo.DispositivosPush (IdDispositivo, IdCuenta, TokenFcm, Plataforma, FechaRegistro, UltimoUso, Activo, AvisosPendientes)
                VALUES (@id, @cuenta, @token, @plataforma, @ahora, @ahora, 1, @avisos);
                SET @creado = 1;
            END
            ELSE
                UPDATE dbo.DispositivosPush SET IdCuenta = @cuenta, Plataforma = @plataforma, AvisosPendientes = @avisos, Activo = 1, UltimoUso = @ahora
                WHERE IdDispositivo = @id;
            COMMIT TRANSACTION;
            SELECT {Columnas}, @creado FROM dbo.DispositivosPush d WHERE d.IdDispositivo = @id;
            """;
        command.Parameters.Add("@nuevo", SqlDbType.UniqueIdentifier).Value = Guid.NewGuid();
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
        command.Parameters.Add("@token", SqlDbType.NVarChar, 512).Value = token;
        command.Parameters.Add("@plataforma", SqlDbType.VarChar, 20).Value = plataforma;
        command.Parameters.Add("@avisos", SqlDbType.Bit).Value = avisosPendientes;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) throw new InvalidOperationException("The device row was not found after registering it.");
        return (Leer(reader), reader.GetBoolean(8));
    }

    public async Task<bool> EliminarAsync(Guid idCuenta, Guid idDispositivo, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM dbo.DispositivosPush WHERE IdDispositivo = @id AND IdCuenta = @cuenta;";
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = idDispositivo;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<bool> DesactivarDeCuentaAsync(Guid idCuenta, Guid idDispositivo, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.DispositivosPush SET Activo = 0 WHERE IdDispositivo = @id AND IdCuenta = @cuenta;";
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = idDispositivo;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task<IReadOnlyList<DispositivoPush>> ListarActivosDeCuentasAsync(IReadOnlyCollection<Guid> cuentas, CancellationToken cancellationToken)
    {
        if (cuentas.Count == 0) return [];
        var result = new List<DispositivoPush>();
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        foreach (var lote in cuentas.Distinct().Chunk(1000))
        {
            await using var command = connection.CreateCommand();
            var lista = SqlNotificaciones.Lista(command, "c", lote, SqlDbType.UniqueIdentifier);
            command.CommandText = $"""
                SELECT {Columnas}
                FROM dbo.DispositivosPush d JOIN dbo.Cuentas c ON c.IdCuenta = d.IdCuenta
                WHERE d.Activo = 1 AND c.Estado = 'Activa' AND d.IdCuenta IN ({lista});
                """;
            result.AddRange(await LeerTodosAsync(command, cancellationToken));
        }
        return result;
    }

    public async Task<IReadOnlyList<DispositivoPush>> ListarActivosDeValidadoresAsync(CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {Columnas}
            FROM dbo.DispositivosPush d JOIN dbo.Cuentas c ON c.IdCuenta = d.IdCuenta
            WHERE d.Activo = 1 AND d.AvisosPendientes = 1 AND c.Estado = 'Activa'
              AND EXISTS (SELECT 1 FROM dbo.CuentaRoles r WHERE r.IdCuenta = d.IdCuenta AND r.Rol = 'Validador');
            """;
        return await LeerTodosAsync(command, cancellationToken);
    }

    public Task DesactivarAsync(IReadOnlyCollection<Guid> dispositivos, CancellationToken cancellationToken) =>
        ActualizarAsync(dispositivos, "Activo = 0", null, cancellationToken);

    public Task MarcarUsoAsync(IReadOnlyCollection<Guid> dispositivos, DateTimeOffset ahora, CancellationToken cancellationToken) =>
        ActualizarAsync(dispositivos, "UltimoUso = @ahora", ahora, cancellationToken);

    private async Task ActualizarAsync(IReadOnlyCollection<Guid> dispositivos, string set, DateTimeOffset? ahora, CancellationToken cancellationToken)
    {
        if (dispositivos.Count == 0) return;
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        foreach (var lote in dispositivos.Distinct().Chunk(1000))
        {
            await using var command = connection.CreateCommand();
            var lista = SqlNotificaciones.Lista(command, "d", lote, SqlDbType.UniqueIdentifier);
            if (ahora is { } a) command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = a.UtcDateTime;
            command.CommandText = $"UPDATE dbo.DispositivosPush SET {set} WHERE IdDispositivo IN ({lista});";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}

/// <summary>
/// Sent notifications in <c>dbo.NotificacionesEnviadas</c>; <c>UX_NotificacionesEnviadas_TipoCuentaIncidente</c> (script 15)
/// guarantees one row per type, account and incident even under concurrency.
/// </summary>
public sealed class SqlNotificacionRepository(IConfiguration configuration) : INotificacionRepository
{
    /// <summary>
    /// A Fallido row of the key goes back to Pendiente (outbox retry, T30) and keeps its id; otherwise a new Pendiente row is
    /// inserted when the key has none. Any other existing result returns no row: never notified twice.
    /// </summary>
    private static string Reclamar(string filtroIncidente, string valorIncidente) => $"""
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;
        DECLARE @reclamada TABLE (IdNotificacion BIGINT);
        UPDATE dbo.NotificacionesEnviadas WITH (UPDLOCK, HOLDLOCK)
        SET Resultado = 'Pendiente', FechaEnvio = @ahora
        OUTPUT INSERTED.IdNotificacion INTO @reclamada
        WHERE Tipo = @tipo AND IdCuenta = @cuenta AND {filtroIncidente} AND Resultado = 'Fallido';
        IF NOT EXISTS (SELECT 1 FROM @reclamada)
            INSERT dbo.NotificacionesEnviadas (Tipo, IdCuenta, IdIncidente, FechaEnvio, Resultado)
            OUTPUT INSERTED.IdNotificacion INTO @reclamada
            SELECT @tipo, @cuenta, {valorIncidente}, @ahora, 'Pendiente'
            WHERE NOT EXISTS (SELECT 1 FROM dbo.NotificacionesEnviadas WITH (UPDLOCK, HOLDLOCK)
                              WHERE Tipo = @tipo AND IdCuenta = @cuenta AND {filtroIncidente});
        COMMIT TRANSACTION;
        SELECT IdNotificacion FROM @reclamada;
        """;

    public async Task<long?> ReclamarAsync(string tipo, Guid idCuenta, Guid idIncidente, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = Reclamar("IdIncidente = @incidente", "@incidente");
        command.Parameters.Add("@tipo", SqlDbType.VarChar, 30).Value = tipo;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
        command.Parameters.Add("@incidente", SqlDbType.UniqueIdentifier).Value = idIncidente;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        try
        {
            return await command.ExecuteScalarAsync(cancellationToken) is long id ? id : null;
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            return null; // claimed concurrently by another instance
        }
    }

    public async Task<long?> ReclamarSinIncidenteAsync(string tipo, Guid idCuenta, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = Reclamar("IdIncidente IS NULL", "NULL");
        command.Parameters.Add("@tipo", SqlDbType.VarChar, 30).Value = tipo;
        command.Parameters.Add("@cuenta", SqlDbType.UniqueIdentifier).Value = idCuenta;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        try
        {
            return await command.ExecuteScalarAsync(cancellationToken) is long id ? id : null;
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            return null;
        }
    }

    public async Task RegistrarResultadoAsync(long idNotificacion, string resultado, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.NotificacionesEnviadas SET Resultado = @resultado WHERE IdNotificacion = @id;";
        command.Parameters.Add("@id", SqlDbType.BigInt).Value = idNotificacion;
        command.Parameters.Add("@resultado", SqlDbType.VarChar, 30).Value = resultado;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

/// <summary>Incident photos for the retention job (<c>IX_Incidentes_FotoVigente</c>, script 15).</summary>
public sealed class SqlIncidenteFotosRepository(IConfiguration configuration) : IIncidenteFotosRepository
{
    public async Task<IReadOnlyList<FotoVencida>> ListarVencidasAsync(DateTimeOffset limite, int maximo, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT TOP (@maximo) IdIncidente, FotoClave FROM dbo.Incidentes
            WHERE FotoClave IS NOT NULL AND FotoEliminadaEn IS NULL AND FechaReporte <= @limite
            ORDER BY FechaReporte, IdIncidente;
            """;
        command.Parameters.Add("@maximo", SqlDbType.Int).Value = maximo;
        command.Parameters.Add("@limite", SqlDbType.DateTime2).Value = limite.UtcDateTime;
        var result = new List<FotoVencida>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(new FotoVencida(reader.GetGuid(0), reader.GetString(1)));
        return result;
    }

    public async Task<bool> MarcarFotoEliminadaAsync(Guid idIncidente, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        await using var connection = await SqlNotificaciones.AbrirAsync(configuration, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.Incidentes SET FotoEliminadaEn = @ahora WHERE IdIncidente = @id AND FotoEliminadaEn IS NULL;";
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = idIncidente;
        command.Parameters.Add("@ahora", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }
}
