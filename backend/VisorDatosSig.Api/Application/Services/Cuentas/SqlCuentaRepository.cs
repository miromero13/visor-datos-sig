using System.Data;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

/// <summary>SQL Server implementation of <see cref="ICuentaRepository"/> over script 13 (ConnectionStrings:MigrationDb).</summary>
public sealed class SqlCuentaRepository(IConfiguration configuration) : ICuentaRepository
{
    private const string SelectCuenta = """
        SELECT c.IdCuenta, c.GoogleSub, c.IdUsuarioLocal, c.Email, c.EmailVerificado, c.Nombre, c.Estado, c.FechaAlta, c.UltimoAcceso, c.FechaEliminacion,
               (SELECT STRING_AGG(r.Rol, ',') FROM dbo.CuentaRoles r WHERE r.IdCuenta = c.IdCuenta) AS Roles
        FROM dbo.Cuentas c
        """;

    internal static SqlConnection Open(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("MigrationDb");
        if (string.IsNullOrWhiteSpace(connectionString)) throw new InvalidOperationException("ConnectionStrings:MigrationDb is not configured.");
        return new SqlConnection(connectionString);
    }

    public async Task<Cuenta> UpsertGoogleAsync(GoogleIdentity identity, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DECLARE @id UNIQUEIDENTIFIER = (SELECT IdCuenta FROM dbo.Cuentas WITH (UPDLOCK, HOLDLOCK) WHERE GoogleSub = @sub);
            IF @id IS NULL
            BEGIN
                SET @id = NEWID();
                INSERT dbo.Cuentas (IdCuenta, GoogleSub, Email, EmailVerificado, Nombre, Estado, FechaAlta, UltimoAcceso)
                VALUES (@id, @sub, @email, @verificado, @nombre, 'Activa', @now, @now);
                INSERT dbo.CuentaRoles (IdCuenta, Rol, AsignadoPor, FechaAsignacion) VALUES (@id, 'Ciudadano', NULL, @now);
            END
            ELSE
                UPDATE dbo.Cuentas SET Email = @email, EmailVerificado = @verificado, Nombre = @nombre, UltimoAcceso = @now
                WHERE IdCuenta = @id AND Estado = 'Activa';
            COMMIT TRANSACTION;
            SELECT @id;
            """;
        command.Parameters.Add("@sub", SqlDbType.NVarChar, 255).Value = identity.Subject;
        command.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = identity.Email;
        command.Parameters.Add("@verificado", SqlDbType.Bit).Value = identity.EmailVerified;
        command.Parameters.Add("@nombre", SqlDbType.NVarChar, 200).Value = (object?)Truncate(identity.Name, 200) ?? DBNull.Value;
        command.Parameters.Add("@now", SqlDbType.DateTime2).Value = now.UtcDateTime;
        var id = (Guid)(await command.ExecuteScalarAsync(cancellationToken))!;
        return (await FindAsync(connection, "c.IdCuenta = @id", p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = id, cancellationToken))!;
    }

    public async Task<Cuenta?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        return await FindAsync(connection, "c.IdCuenta = @id", p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = id, cancellationToken);
    }

    public async Task<Cuenta?> FindByUsuarioLocalAsync(int idUsuarioLocal, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        return await FindAsync(connection, "c.IdUsuarioLocal = @local", p => p.Add("@local", SqlDbType.Int).Value = idUsuarioLocal, cancellationToken);
    }

    public async Task TouchAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.Cuentas SET UltimoAcceso = @now WHERE IdCuenta = @id AND Estado = 'Activa';";
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        command.Parameters.Add("@now", SqlDbType.DateTime2).Value = now.UtcDateTime;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<VinculoLocalResultado> VincularLocalAsync(Guid id, int idUsuarioLocal, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DECLARE @actual INT, @estado VARCHAR(20), @resultado INT;
            SELECT @actual = IdUsuarioLocal, @estado = Estado FROM dbo.Cuentas WITH (UPDLOCK, HOLDLOCK) WHERE IdCuenta = @id;
            IF @estado IS NULL OR @estado = 'Eliminada' SET @resultado = 1;
            ELSE IF @actual = @local SET @resultado = 0;
            ELSE IF @actual IS NOT NULL SET @resultado = 3;
            ELSE IF EXISTS (SELECT 1 FROM dbo.Cuentas WITH (UPDLOCK, HOLDLOCK) WHERE IdUsuarioLocal = @local) SET @resultado = 2;
            ELSE
            BEGIN
                UPDATE dbo.Cuentas SET IdUsuarioLocal = @local WHERE IdCuenta = @id;
                SET @resultado = 0;
            END
            COMMIT TRANSACTION;
            SELECT @resultado;
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        command.Parameters.Add("@local", SqlDbType.Int).Value = idUsuarioLocal;
        return (int)(await command.ExecuteScalarAsync(cancellationToken))! switch
        {
            0 => VinculoLocalResultado.Vinculada,
            1 => VinculoLocalResultado.CuentaNoEncontrada,
            2 => VinculoLocalResultado.LocalVinculadaAOtraCuenta,
            _ => VinculoLocalResultado.CuentaVinculadaAOtroLocal
        };
    }

    public async Task<PaginaCuentas> ListAsync(string? buscar, int page, int pageSize, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        const string filter = "c.Estado <> 'Eliminada' AND (@buscar IS NULL OR c.Email LIKE @patron ESCAPE '\\' OR c.Nombre LIKE @patron ESCAPE '\\')";
        void Parameters(SqlParameterCollection p)
        {
            p.Add("@buscar", SqlDbType.NVarChar, 200).Value = (object?)buscar ?? DBNull.Value;
            p.Add("@patron", SqlDbType.NVarChar, 210).Value = buscar is null ? DBNull.Value : "%" + EscapeLike(buscar) + "%";
        }

        await using var count = connection.CreateCommand();
        count.CommandText = $"SELECT COUNT(*) FROM dbo.Cuentas c WHERE {filter};";
        Parameters(count.Parameters);
        var total = (int)(await count.ExecuteScalarAsync(cancellationToken))!;

        await using var command = connection.CreateCommand();
        command.CommandText = $"{SelectCuenta} WHERE {filter} ORDER BY c.FechaAlta DESC, c.IdCuenta OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY;";
        Parameters(command.Parameters);
        command.Parameters.Add("@skip", SqlDbType.Int).Value = (page - 1) * pageSize;
        command.Parameters.Add("@take", SqlDbType.Int).Value = pageSize;
        var items = new List<Cuenta>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) items.Add(Read(reader));
        return new PaginaCuentas(items, total, page, pageSize);
    }

    public async Task<Cuenta?> SetRolesAsync(Guid id, IReadOnlyCollection<string> roles, Guid asignadoPor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            IF NOT EXISTS (SELECT 1 FROM dbo.Cuentas WITH (UPDLOCK, HOLDLOCK) WHERE IdCuenta = @id AND Estado <> 'Eliminada')
            BEGIN
                COMMIT TRANSACTION;
                SELECT CAST(0 AS BIT);
                RETURN;
            END;
            DECLARE @roles TABLE (Rol VARCHAR(20) PRIMARY KEY);
            INSERT @roles (Rol) SELECT DISTINCT value FROM STRING_SPLIT(@lista, ',') WHERE value <> '';
            DELETE FROM dbo.CuentaRoles WHERE IdCuenta = @id AND Rol NOT IN (SELECT Rol FROM @roles);
            INSERT dbo.CuentaRoles (IdCuenta, Rol, AsignadoPor, FechaAsignacion)
            SELECT @id, r.Rol, @por, @now FROM @roles r
            WHERE NOT EXISTS (SELECT 1 FROM dbo.CuentaRoles x WHERE x.IdCuenta = @id AND x.Rol = r.Rol);
            COMMIT TRANSACTION;
            SELECT CAST(1 AS BIT);
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        command.Parameters.Add("@lista", SqlDbType.VarChar, 200).Value = string.Join(',', roles);
        command.Parameters.Add("@por", SqlDbType.UniqueIdentifier).Value = asignadoPor;
        command.Parameters.Add("@now", SqlDbType.DateTime2).Value = now.UtcDateTime;
        if (!(bool)(await command.ExecuteScalarAsync(cancellationToken))!) return null;
        return await FindAsync(connection, "c.IdCuenta = @id", p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = id, cancellationToken);
    }

    public async Task<bool> MarcarEliminadaAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DELETE FROM dbo.CuentaRoles WHERE IdCuenta = @id;
            UPDATE dbo.Cuentas
               SET GoogleSub = NULL, IdUsuarioLocal = NULL, Email = NULL, EmailVerificado = 0, Nombre = NULL,
                   Estado = 'Eliminada', FechaEliminacion = @now
             WHERE IdCuenta = @id AND Estado <> 'Eliminada';
            DECLARE @filas INT = @@ROWCOUNT;
            COMMIT TRANSACTION;
            SELECT @filas;
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        command.Parameters.Add("@now", SqlDbType.DateTime2).Value = now.UtcDateTime;
        return (int)(await command.ExecuteScalarAsync(cancellationToken))! == 1;
    }

    private static async Task<Cuenta?> FindAsync(SqlConnection connection, string where, Action<SqlParameterCollection> parameters, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"{SelectCuenta} WHERE {where};";
        parameters(command.Parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
    }

    private static Cuenta Read(SqlDataReader reader)
    {
        DateTimeOffset Utc(int ordinal) => new(DateTime.SpecifyKind(reader.GetDateTime(ordinal), DateTimeKind.Utc));
        var roles = reader.IsDBNull(10) ? [] : reader.GetString(10).Split(',');
        return new Cuenta(
            reader.GetGuid(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetInt32(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.GetBoolean(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.GetString(6),
            Utc(7),
            reader.IsDBNull(8) ? null : Utc(8),
            reader.IsDBNull(9) ? null : Utc(9),
            RolesAlerta.Todos.Where(roles.Contains).ToArray());
    }

    private static string? Truncate(string? value, int length) => value is null || value.Length <= length ? value : value[..length];

    private static string EscapeLike(string value) => value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");
}

/// <summary>
/// Account deletion step for the tables of script 13 owned by the account: zone subscriptions, saved places, push
/// devices and sent notifications addressed to the account. One transaction; idempotent.
/// </summary>
public sealed class SqlDatosDeCuenta(IConfiguration configuration) : ICuentaDatosEliminables
{
    public string Nombre => "lugares-dispositivos-suscripciones-notificaciones";

    public async Task EliminarAsync(Guid idCuenta, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DELETE FROM dbo.SuscripcionesZona WHERE IdCuenta = @id;
            DELETE FROM dbo.LugaresGuardados WHERE IdCuenta = @id;
            DELETE FROM dbo.DispositivosPush WHERE IdCuenta = @id;
            DELETE FROM dbo.NotificacionesEnviadas WHERE IdCuenta = @id;
            COMMIT TRANSACTION;
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = idCuenta;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
