using System.Data;
using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

/// <summary>SQL Server implementation of <see cref="ICuentaRepository"/> over script 13 (ConnectionStrings:MigrationDb).</summary>
public sealed class SqlCuentaRepository(IConfiguration configuration) : ICuentaRepository
{
    /// <summary>
    /// SQL predicate: account <c>@id</c> is active, has Administrador and no other active account has it. The other
    /// administrators' rows are read with UPDLOCK/HOLDLOCK so that two concurrent removals cannot both pass.
    /// </summary>
    private const string UltimoAdministrador = """
        EXISTS (SELECT 1 FROM dbo.Cuentas c JOIN dbo.CuentaRoles r ON r.IdCuenta = c.IdCuenta
                WHERE c.IdCuenta = @id AND c.Estado = 'Activa' AND r.Rol = 'Administrador')
        AND NOT EXISTS (SELECT 1 FROM dbo.CuentaRoles r WITH (UPDLOCK, HOLDLOCK) JOIN dbo.Cuentas c ON c.IdCuenta = r.IdCuenta
                        WHERE r.Rol = 'Administrador' AND r.IdCuenta <> @id AND c.Estado = 'Activa')
        """;

    private const string SelectCuenta = """
        SELECT c.IdCuenta, c.GoogleSub, c.IdUsuarioLocal, c.Email, c.EmailVerificado, c.Nombre, c.Estado, c.FechaAlta, c.UltimoAcceso, c.FechaEliminacion,
               (SELECT STRING_AGG(r.Rol, ',') FROM dbo.CuentaRoles r WHERE r.IdCuenta = c.IdCuenta) AS Roles,
               c.CodigoCuadrilla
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
            -- T35: the ADMIN_EMAIL account (active, email set, linked to a local user, no Google identity) takes this
            -- verified Google identity, so the first administrator keeps one account whichever way they sign in.
            -- The local-user link is required on purpose: any other account with an email is never claimed by email.
            IF @id IS NULL AND @verificado = 1
            BEGIN
                SET @id = (SELECT TOP (1) IdCuenta FROM dbo.Cuentas WITH (UPDLOCK, HOLDLOCK)
                           WHERE GoogleSub IS NULL AND IdUsuarioLocal IS NOT NULL AND Estado = 'Activa'
                             AND LOWER(Email) = LOWER(@email) ORDER BY FechaAlta);
                IF @id IS NOT NULL UPDATE dbo.Cuentas SET GoogleSub = @sub WHERE IdCuenta = @id;
            END
            IF @id IS NULL
            BEGIN
                SET @id = NEWID();
                INSERT dbo.Cuentas (IdCuenta, GoogleSub, Email, EmailVerificado, Nombre, Estado, FechaAlta, UltimoAcceso)
                VALUES (@id, @sub, @email, @verificado, @nombre, 'Activa', @now, @now);
                INSERT dbo.CuentaRoles (IdCuenta, Rol, AsignadoPor, FechaAsignacion) VALUES (@id, 'Ciudadano', NULL, @now);
                INSERT dbo.CuentaRolesHistorial (IdCuenta, Rol, Accion, AsignadoPor, Fecha) VALUES (@id, 'Ciudadano', 'Asignado', 'sistema', @now);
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

    public async Task<PaginaCuentas> ListAsync(string? buscar, string? rol, int page, int pageSize, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        const string filter = """
            c.Estado <> 'Eliminada' AND (@buscar IS NULL OR c.Email LIKE @patron ESCAPE '\' OR c.Nombre LIKE @patron ESCAPE '\')
            AND (@rol IS NULL OR EXISTS (SELECT 1 FROM dbo.CuentaRoles fr WHERE fr.IdCuenta = c.IdCuenta AND fr.Rol = @rol))
            """;
        void Parameters(SqlParameterCollection p)
        {
            p.Add("@buscar", SqlDbType.NVarChar, 200).Value = (object?)buscar ?? DBNull.Value;
            p.Add("@patron", SqlDbType.NVarChar, 210).Value = buscar is null ? DBNull.Value : "%" + EscapeLike(buscar) + "%";
            p.Add("@rol", SqlDbType.VarChar, 20).Value = (object?)rol ?? DBNull.Value;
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
        command.CommandText = $"""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            IF NOT EXISTS (SELECT 1 FROM dbo.Cuentas WITH (UPDLOCK, HOLDLOCK) WHERE IdCuenta = @id AND Estado <> 'Eliminada')
            BEGIN
                COMMIT TRANSACTION;
                SELECT 0;
                RETURN;
            END;
            DECLARE @roles TABLE (Rol VARCHAR(20) PRIMARY KEY);
            INSERT @roles (Rol) SELECT DISTINCT value FROM STRING_SPLIT(@lista, ',') WHERE value <> '';
            IF NOT EXISTS (SELECT 1 FROM @roles WHERE Rol = 'Administrador') AND {UltimoAdministrador}
            BEGIN
                COMMIT TRANSACTION;
                SELECT 2;
                RETURN;
            END;
            DECLARE @porTexto VARCHAR(36) = LOWER(CONVERT(VARCHAR(36), @por));
            -- History first (withdrawn, then assigned), in the canonical role order.
            INSERT dbo.CuentaRolesHistorial (IdCuenta, Rol, Accion, AsignadoPor, Fecha)
            SELECT @id, x.Rol, 'Retirado', @porTexto, @now FROM dbo.CuentaRoles x
            WHERE x.IdCuenta = @id AND x.Rol NOT IN (SELECT Rol FROM @roles)
            ORDER BY CHARINDEX(',' + x.Rol + ',', ',Ciudadano,Validador,Cuadrilla,Administrador,');
            INSERT dbo.CuentaRolesHistorial (IdCuenta, Rol, Accion, AsignadoPor, Fecha)
            SELECT @id, r.Rol, 'Asignado', @porTexto, @now FROM @roles r
            WHERE NOT EXISTS (SELECT 1 FROM dbo.CuentaRoles x WHERE x.IdCuenta = @id AND x.Rol = r.Rol)
            ORDER BY CHARINDEX(',' + r.Rol + ',', ',Ciudadano,Validador,Cuadrilla,Administrador,');
            DELETE FROM dbo.CuentaRoles WHERE IdCuenta = @id AND Rol NOT IN (SELECT Rol FROM @roles);
            INSERT dbo.CuentaRoles (IdCuenta, Rol, AsignadoPor, FechaAsignacion)
            SELECT @id, r.Rol, @por, @now FROM @roles r
            WHERE NOT EXISTS (SELECT 1 FROM dbo.CuentaRoles x WHERE x.IdCuenta = @id AND x.Rol = r.Rol);
            COMMIT TRANSACTION;
            SELECT 1;
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        command.Parameters.Add("@lista", SqlDbType.VarChar, 200).Value = string.Join(',', roles);
        command.Parameters.Add("@por", SqlDbType.UniqueIdentifier).Value = asignadoPor;
        command.Parameters.Add("@now", SqlDbType.DateTime2).Value = now.UtcDateTime;
        switch ((int)(await command.ExecuteScalarAsync(cancellationToken))!)
        {
            case 0: return null;
            case 2: throw new UltimoAdministradorException();
        }
        return await FindAsync(connection, "c.IdCuenta = @id", p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = id, cancellationToken);
    }

    public async Task<bool> MarcarEliminadaAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            IF {UltimoAdministrador}
            BEGIN
                COMMIT TRANSACTION;
                SELECT -1;
                RETURN;
            END;
            INSERT dbo.CuentaRolesHistorial (IdCuenta, Rol, Accion, AsignadoPor, Fecha)
            SELECT IdCuenta, Rol, 'Retirado', 'sistema', @now FROM dbo.CuentaRoles WHERE IdCuenta = @id
            ORDER BY CHARINDEX(',' + Rol + ',', ',Ciudadano,Validador,Cuadrilla,Administrador,');
            DELETE FROM dbo.CuentaRoles WHERE IdCuenta = @id;
            UPDATE dbo.Cuentas
               SET GoogleSub = NULL, IdUsuarioLocal = NULL, Email = NULL, EmailVerificado = 0, Nombre = NULL,
                   CodigoCuadrilla = NULL, Estado = 'Eliminada', FechaEliminacion = @now
             WHERE IdCuenta = @id AND Estado <> 'Eliminada';
            DECLARE @filas INT = @@ROWCOUNT;
            COMMIT TRANSACTION;
            SELECT @filas;
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        command.Parameters.Add("@now", SqlDbType.DateTime2).Value = now.UtcDateTime;
        var filas = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        if (filas == -1) throw new UltimoAdministradorException();
        return filas == 1;
    }

    public async Task<bool> EsUltimoAdministradorActivoAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT CAST(CASE WHEN {UltimoAdministrador.Replace("WITH (UPDLOCK, HOLDLOCK) ", "")} THEN 1 ELSE 0 END AS BIT);";
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<Cuenta?> AsignarRolPorConfiguracionAsync(Guid id, string rol, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            IF NOT EXISTS (SELECT 1 FROM dbo.Cuentas WITH (UPDLOCK, HOLDLOCK) WHERE IdCuenta = @id AND Estado = 'Activa')
            BEGIN
                COMMIT TRANSACTION;
                SELECT CAST(0 AS BIT);
                RETURN;
            END;
            IF NOT EXISTS (SELECT 1 FROM dbo.CuentaRoles WITH (UPDLOCK, HOLDLOCK) WHERE IdCuenta = @id AND Rol = @rol)
            BEGIN
                INSERT dbo.CuentaRoles (IdCuenta, Rol, AsignadoPor, FechaAsignacion) VALUES (@id, @rol, NULL, @now);
                INSERT dbo.CuentaRolesHistorial (IdCuenta, Rol, Accion, AsignadoPor, Fecha) VALUES (@id, @rol, 'Asignado', 'configuracion', @now);
            END;
            COMMIT TRANSACTION;
            SELECT CAST(1 AS BIT);
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        command.Parameters.Add("@rol", SqlDbType.VarChar, 20).Value = rol;
        command.Parameters.Add("@now", SqlDbType.DateTime2).Value = now.UtcDateTime;
        if (!(bool)(await command.ExecuteScalarAsync(cancellationToken))!) return null;
        return await FindAsync(connection, "c.IdCuenta = @id", p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = id, cancellationToken);
    }

    public async Task<(VinculoLocalResultado Resultado, Cuenta? Cuenta)> CrearCuentaLocalAsync(AuthUser usuarioLocal, IReadOnlyCollection<string> roles, Guid asignadoPor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            IF EXISTS (SELECT 1 FROM dbo.Cuentas WITH (UPDLOCK, HOLDLOCK) WHERE IdUsuarioLocal = @local)
            BEGIN
                COMMIT TRANSACTION;
                SELECT CAST(NULL AS UNIQUEIDENTIFIER);
                RETURN;
            END;
            DECLARE @id UNIQUEIDENTIFIER = NEWID();
            DECLARE @porTexto VARCHAR(36) = LOWER(CONVERT(VARCHAR(36), @por));
            DECLARE @roles TABLE (Rol VARCHAR(20) PRIMARY KEY);
            INSERT @roles (Rol) SELECT DISTINCT value FROM STRING_SPLIT(@lista, ',') WHERE value <> '';
            INSERT dbo.Cuentas (IdCuenta, GoogleSub, IdUsuarioLocal, Email, EmailVerificado, Nombre, Estado, FechaAlta)
            VALUES (@id, NULL, @local, NULL, 0, @nombre, 'Activa', @now);
            INSERT dbo.CuentaRoles (IdCuenta, Rol, AsignadoPor, FechaAsignacion) SELECT @id, Rol, @por, @now FROM @roles;
            INSERT dbo.CuentaRolesHistorial (IdCuenta, Rol, Accion, AsignadoPor, Fecha)
            SELECT @id, Rol, 'Asignado', @porTexto, @now FROM @roles
            ORDER BY CHARINDEX(',' + Rol + ',', ',Ciudadano,Validador,Cuadrilla,Administrador,');
            COMMIT TRANSACTION;
            SELECT @id;
            """;
        command.Parameters.Add("@local", SqlDbType.Int).Value = usuarioLocal.Id;
        command.Parameters.Add("@nombre", SqlDbType.NVarChar, 200).Value = (object?)Truncate(usuarioLocal.Name, 200) ?? DBNull.Value;
        command.Parameters.Add("@lista", SqlDbType.VarChar, 200).Value = string.Join(',', roles);
        command.Parameters.Add("@por", SqlDbType.UniqueIdentifier).Value = asignadoPor;
        command.Parameters.Add("@now", SqlDbType.DateTime2).Value = now.UtcDateTime;
        if (await command.ExecuteScalarAsync(cancellationToken) is not Guid id) return (VinculoLocalResultado.LocalVinculadaAOtraCuenta, null);
        return (VinculoLocalResultado.Vinculada, await FindAsync(connection, "c.IdCuenta = @id", p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = id, cancellationToken));
    }

    /// <summary>
    /// One transaction: the duplicate checks (UPDLOCK, HOLDLOCK) hold their ranges until the inserts commit, so two concurrent
    /// requests cannot both create the login or the email. Hash from <see cref="UserManagementService.HashPassword"/>, the
    /// same as every local user; no water-module role or menu (the person only needs the Alerta account).
    /// </summary>
    public async Task<(ResultadoIntegrante Resultado, Cuenta? Cuenta, int? IdUsuario)> CrearIntegranteAsync(NuevoIntegrante integrante, IReadOnlyCollection<string> roles, Guid asignadoPor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var (hash, salt, iteraciones) = UserManagementService.HashPassword(integrante.Clave);
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            IF EXISTS (SELECT 1 FROM dbo.Usuarios WITH (UPDLOCK, HOLDLOCK) WHERE LOWER(Login) = LOWER(@login))
            BEGIN
                COMMIT TRANSACTION;
                SELECT 1, CAST(NULL AS UNIQUEIDENTIFIER), CAST(NULL AS INT);
                RETURN;
            END;
            IF EXISTS (SELECT 1 FROM dbo.Cuentas WITH (UPDLOCK, HOLDLOCK) WHERE Estado <> 'Eliminada' AND LOWER(Email) = LOWER(@email))
            BEGIN
                COMMIT TRANSACTION;
                SELECT 2, CAST(NULL AS UNIQUEIDENTIFIER), CAST(NULL AS INT);
                RETURN;
            END;
            DECLARE @usuario TABLE (Id INT);
            INSERT dbo.Usuarios (Login, Nombre, PasswordHash, PasswordSalt, Iteraciones, Activo)
            OUTPUT INSERTED.IdUsuario INTO @usuario
            VALUES (@login, @nombre, @hash, @salt, @iteraciones, 1);
            DECLARE @local INT = (SELECT Id FROM @usuario);
            DECLARE @id UNIQUEIDENTIFIER = NEWID();
            DECLARE @porTexto VARCHAR(36) = LOWER(CONVERT(VARCHAR(36), @por));
            DECLARE @roles TABLE (Rol VARCHAR(20) PRIMARY KEY);
            INSERT @roles (Rol) SELECT DISTINCT value FROM STRING_SPLIT(@lista, ',') WHERE value <> '';
            INSERT dbo.Cuentas (IdCuenta, GoogleSub, IdUsuarioLocal, Email, EmailVerificado, Nombre, Estado, FechaAlta)
            VALUES (@id, NULL, @local, @email, 0, @nombre, 'Activa', @now);
            INSERT dbo.CuentaRoles (IdCuenta, Rol, AsignadoPor, FechaAsignacion) SELECT @id, Rol, @por, @now FROM @roles;
            INSERT dbo.CuentaRolesHistorial (IdCuenta, Rol, Accion, AsignadoPor, Fecha)
            SELECT @id, Rol, 'Asignado', @porTexto, @now FROM @roles
            ORDER BY CHARINDEX(',' + Rol + ',', ',Ciudadano,Validador,Cuadrilla,Administrador,');
            COMMIT TRANSACTION;
            SELECT 0, @id, @local;
            """;
        command.Parameters.Add("@login", SqlDbType.NVarChar, 50).Value = integrante.Login;
        command.Parameters.Add("@email", SqlDbType.NVarChar, 320).Value = integrante.Email.ToLowerInvariant();
        command.Parameters.Add("@nombre", SqlDbType.NVarChar, 120).Value = integrante.Nombre;
        command.Parameters.Add("@hash", SqlDbType.VarBinary, 32).Value = hash;
        command.Parameters.Add("@salt", SqlDbType.VarBinary, 32).Value = salt;
        command.Parameters.Add("@iteraciones", SqlDbType.Int).Value = iteraciones;
        command.Parameters.Add("@lista", SqlDbType.VarChar, 200).Value = string.Join(',', roles);
        command.Parameters.Add("@por", SqlDbType.UniqueIdentifier).Value = asignadoPor;
        command.Parameters.Add("@now", SqlDbType.DateTime2).Value = now.UtcDateTime;
        int resultado;
        Guid id = default;
        int idUsuario = default;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken)) throw new InvalidOperationException("Team member creation returned no row.");
            resultado = reader.GetInt32(0);
            if (resultado == 0) { id = reader.GetGuid(1); idUsuario = reader.GetInt32(2); }
        }
        return resultado switch
        {
            1 => (ResultadoIntegrante.LoginExistente, null, null),
            2 => (ResultadoIntegrante.EmailExistente, null, null),
            _ => (ResultadoIntegrante.Creado, await FindAsync(connection, "c.IdCuenta = @id", p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = id, cancellationToken), idUsuario)
        };
    }

    public async Task<(ResultadoCodigoCuadrilla Resultado, Cuenta? Cuenta)> SetCodigoCuadrillaAsync(Guid id, string? codigo, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DECLARE @estado VARCHAR(20), @actual VARCHAR(8), @resultado INT;
            SELECT @estado = Estado, @actual = CodigoCuadrilla
            FROM dbo.Cuentas WITH (UPDLOCK, HOLDLOCK) WHERE IdCuenta = @id;
            IF @estado IS NULL OR @estado = 'Eliminada' SET @resultado = 2;
            ELSE IF (@actual IS NULL AND @codigo IS NULL) OR (@actual = @codigo) SET @resultado = 1;
            ELSE IF @codigo IS NOT NULL AND NOT EXISTS (
                SELECT 1 FROM dbo.CuentaRoles WITH (UPDLOCK, HOLDLOCK) WHERE IdCuenta = @id AND Rol = 'Cuadrilla')
                SET @resultado = 3;
            ELSE IF @codigo IS NOT NULL AND EXISTS (
                SELECT 1 FROM dbo.Cuentas WITH (UPDLOCK, HOLDLOCK) WHERE IdCuenta <> @id AND CodigoCuadrilla = @codigo)
                SET @resultado = 4;
            ELSE
            BEGIN
                UPDATE dbo.Cuentas SET CodigoCuadrilla = @codigo WHERE IdCuenta = @id;
                SET @resultado = 0;
            END;
            COMMIT TRANSACTION;
            SELECT @resultado;
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        command.Parameters.Add("@codigo", SqlDbType.VarChar, CodigosCuadrilla.MaxLongitud).Value = (object?)codigo ?? DBNull.Value;
        int resultado;
        try
        {
            resultado = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            resultado = 4;
        }
        if (resultado == 2) return (ResultadoCodigoCuadrilla.CuentaNoEncontrada, null);
        var cuenta = await FindAsync(connection, "c.IdCuenta = @id", p => p.Add("@id", SqlDbType.UniqueIdentifier).Value = id, cancellationToken);
        return (resultado switch
        {
            0 => ResultadoCodigoCuadrilla.Guardado,
            1 => ResultadoCodigoCuadrilla.SinCambios,
            3 => ResultadoCodigoCuadrilla.SinRolCuadrilla,
            _ => ResultadoCodigoCuadrilla.Duplicado
        }, cuenta);
    }

    public async Task<IReadOnlyList<CambioRol>?> HistorialRolesAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var connection = Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.Cuentas WHERE IdCuenta = @id) THEN 1 ELSE 0 END AS BIT);
            SELECT Rol, Accion, AsignadoPor, Fecha FROM dbo.CuentaRolesHistorial WHERE IdCuenta = @id ORDER BY Fecha, IdHistorial;
            """;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = id;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) || !reader.GetBoolean(0)) return null;
        await reader.NextResultAsync(cancellationToken);
        var items = new List<CambioRol>();
        while (await reader.ReadAsync(cancellationToken))
            items.Add(new CambioRol(reader.GetString(0), reader.GetString(1), reader.GetString(2), new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(3), DateTimeKind.Utc))));
        return items;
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
            RolesAlerta.Todos.Where(roles.Contains).ToArray(),
            reader.IsDBNull(11) ? null : reader.GetString(11));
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
