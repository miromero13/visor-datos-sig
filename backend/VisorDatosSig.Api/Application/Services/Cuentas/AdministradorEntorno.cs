using System.Data;
using System.Net.Mail;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VisorDatosSig.Api;

/// <summary>The account created from <c>ADMIN_EMAIL</c>: the Alerta account and its linked local (water-module) user.</summary>
public sealed record AdministradorEntornoCreado(Guid IdCuenta, int IdUsuario);

public interface IAdministradorEntornoStore
{
    /// <summary>
    /// Creates, in one transaction, the local user <paramref name="email"/> (water role Administrador, every active menu)
    /// and the Alerta account linked to it with that email and the role Administrador (assigned by
    /// <see cref="OrigenesRol.Configuracion"/>). Returns null, changing nothing, when a local user with that login or an
    /// account with that email already exists (any letter case).
    /// </summary>
    Task<AdministradorEntornoCreado?> CrearSiNoExisteAsync(string email, string clave, DateTimeOffset ahora, CancellationToken cancellationToken);

    /// <summary>True when an active Alerta account or an active local user has the Administrador role.</summary>
    Task<bool> HayAdministradorActivoAsync(CancellationToken cancellationToken);
}

/// <summary>
/// First administrator from the environment (T35, S12): with <c>ADMIN_EMAIL</c> and <c>ADMIN_PASSWORD</c> (or
/// <c>ADMIN_PASSWORD_FILE</c>, which wins), API startup creates one account that signs in with that email and password
/// in the panel (<c>POST /api/auth/alerta/local</c>, D30) and in the water module (<c>POST /api/auth/login</c>), with the
/// Alerta role Administrador and the water-module role Administrador. A later Google sign-in with the same verified
/// email reaches the same account. An existing account is never changed. The password is never logged or echoed.
/// See <c>backend/docs/cuentas.md</c>.
/// </summary>
public static class AdministradorEntorno
{
    public const string VariableEmail = "ADMIN_EMAIL";
    public const string VariableClave = "ADMIN_PASSWORD";
    public const string VariableArchivo = "ADMIN_PASSWORD_FILE";
    /// <summary><c>dbo.Usuarios.Login</c> is NVARCHAR(50) and the email is the local login.</summary>
    public const int MaxEmail = 50;

    public const string FaltaClave = "Falta ADMIN_PASSWORD (o ADMIN_PASSWORD_FILE): para crear el administrador inicial hacen falta ADMIN_EMAIL y su contraseña.";
    public const string FaltaEmail = "Falta ADMIN_EMAIL: para crear el administrador inicial hacen falta ADMIN_EMAIL y ADMIN_PASSWORD (o ADMIN_PASSWORD_FILE).";
    public const string EmailInvalido = "ADMIN_EMAIL debe ser un correo válido de hasta 50 caracteres.";
    public const string ClaveDebil = "ADMIN_PASSWORD no cumple la política de contraseñas: al menos 16 caracteres, con mayúscula, minúscula, dígito y símbolo.";
    public const string ArchivoIlegible = "No se pudo leer el archivo indicado en ADMIN_PASSWORD_FILE.";
    public const string Fallo = "No se pudo crear el administrador inicial: revisá la conexión a la base de datos y que los scripts estén aplicados.";

    public static IServiceCollection AddAdministradorEntorno(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<AuthAuditService>();
        // SQL Server storage (scripts 01, 07, 08, 13). Tests register an in-memory implementation before this call.
        services.TryAddSingleton<IAdministradorEntornoStore, SqlAdministradorEntornoStore>();
        return services;
    }

    /// <summary>Email and password from configuration, or the startup error. (null, null, null): not configured.</summary>
    public static (string? Email, string? Clave, string? Error) Leer(IConfiguration configuration)
    {
        var email = configuration[VariableEmail]?.Trim();
        string? clave;
        var archivo = configuration[VariableArchivo]?.Trim();
        if (!string.IsNullOrEmpty(archivo))
        {
            try { clave = File.ReadAllText(archivo).TrimEnd('\r', '\n'); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return (null, null, ArchivoIlegible);
            }
        }
        else clave = configuration[VariableClave];

        var hayEmail = !string.IsNullOrEmpty(email);
        var hayClave = !string.IsNullOrWhiteSpace(clave);
        if (!hayEmail && !hayClave) return (null, null, null);
        if (!hayEmail) return (null, null, FaltaEmail);
        if (!hayClave) return (null, null, FaltaClave);
        if (!EmailValido(email!)) return (null, null, EmailInvalido);
        if (!AdministradorInicial.ClaveRobusta(clave)) return (null, null, ClaveDebil);
        return (email!.ToLowerInvariant(), clave, null);
    }

    private static bool EmailValido(string email) => EmailValido(email, MaxEmail);

    /// <summary>One plain address (no display name, no spaces) of up to <paramref name="max"/> characters with a dotted host.</summary>
    internal static bool EmailValido(string email, int max) =>
        email.Length <= max && !email.Any(char.IsWhiteSpace) &&
        MailAddress.TryCreate(email, out var direccion) && direccion.Address == email && direccion.Host.Contains('.');

    /// <summary>
    /// Runs once at API startup. Returns false (the caller stops the API with exit code 1) for an incomplete or invalid
    /// configuration or when the account cannot be created; <paramref name="error"/> gets one fixed Spanish line.
    /// </summary>
    public static async Task<bool> AplicarAsync(IServiceProvider services, TextWriter error, CancellationToken cancellationToken = default)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AdministradorEntorno).FullName!);
        var store = services.GetRequiredService<IAdministradorEntornoStore>();
        var (email, clave, problema) = Leer(configuration);
        if (problema is not null)
        {
            await error.WriteLineAsync(problema);
            return false;
        }
        if (email is null)
        {
            try
            {
                if (!await store.HayAdministradorActivoAsync(cancellationToken))
                    logger.LogWarning("No hay administrador inicial configurado (ADMIN_EMAIL y ADMIN_PASSWORD) y la base no tiene una cuenta administradora activa.");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning("No se pudo comprobar si hay una cuenta administradora activa ({Tipo}).", exception.GetType().Name);
            }
            return true;
        }
        try
        {
            var creado = await store.CrearSiNoExisteAsync(email, clave!, services.GetRequiredService<TimeProvider>().GetUtcNow(), cancellationToken);
            if (creado is null)
            {
                logger.LogInformation("Administrador inicial: ya existe una cuenta con ADMIN_EMAIL; no se modificó.");
                return true;
            }
            services.GetRequiredService<AuthAuditService>().Record("AdministradorInicialCreado", login: "cuenta:" + creado.IdCuenta, reason: "usuario:" + creado.IdUsuario);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The exception type only: SQL messages may carry server details, and nothing may carry the password.
            logger.LogError("No se pudo crear el administrador inicial ({Tipo}).", exception.GetType().Name);
            await error.WriteLineAsync(Fallo);
            return false;
        }
    }
}

/// <summary>
/// SQL storage of <see cref="AdministradorEntorno"/>: one serializable transaction under an application lock, so several
/// API instances starting together create a single account. Hash from <see cref="UserManagementService.HashPassword"/>
/// (the same as every local user); menus from <see cref="AdministradorInicial.MenusSql"/>; the Alerta account and its
/// role history follow <see cref="SqlCuentaRepository.CrearCuentaLocalAsync"/>.
/// </summary>
public sealed class SqlAdministradorEntornoStore(IConfiguration configuration) : IAdministradorEntornoStore
{
    public async Task<AdministradorEntornoCreado?> CrearSiNoExisteAsync(string email, string clave, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        var (hash, salt, iteraciones) = UserManagementService.HashPassword(clave);
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SET XACT_ABORT ON;
            SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
            BEGIN TRANSACTION;
            DECLARE @lock INT;
            EXEC @lock = sys.sp_getapplock @Resource = N'VisorDatosSIG.AdministradorEntorno', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
            IF @lock < 0 THROW 51000, 'Administrador inicial: lock timeout.', 1;
            IF EXISTS (SELECT 1 FROM dbo.Usuarios WITH (UPDLOCK, HOLDLOCK) WHERE LOWER(Login) = LOWER(@email))
               OR EXISTS (SELECT 1 FROM dbo.Cuentas WITH (UPDLOCK, HOLDLOCK) WHERE LOWER(Email) = LOWER(@email))
            BEGIN
                COMMIT TRANSACTION;
                SELECT CAST(NULL AS UNIQUEIDENTIFIER), CAST(NULL AS INT);
                RETURN;
            END;
            DECLARE @usuario TABLE (Id INT);
            INSERT dbo.Usuarios (Login, Nombre, PasswordHash, PasswordSalt, Iteraciones, Activo)
            OUTPUT INSERTED.IdUsuario INTO @usuario
            VALUES (@email, N'Administrador', @hash, @salt, @iteraciones, 1);
            DECLARE @id INT = (SELECT Id FROM @usuario);
            INSERT dbo.UsuariosRoles (IdUsuario, IdRol) SELECT @id, IdRol FROM dbo.Roles WHERE NombreRol = 'Administrador' AND Estado = 1;
            IF @@ROWCOUNT <> 1 THROW 51000, 'Administrador inicial: water role missing.', 1;
            {AdministradorInicial.MenusSql}
            DECLARE @cuenta UNIQUEIDENTIFIER = NEWID();
            INSERT dbo.Cuentas (IdCuenta, GoogleSub, IdUsuarioLocal, Email, EmailVerificado, Nombre, Estado, FechaAlta)
            VALUES (@cuenta, NULL, @id, @email, 0, NULL, 'Activa', @now);
            INSERT dbo.CuentaRoles (IdCuenta, Rol, AsignadoPor, FechaAsignacion) VALUES (@cuenta, 'Administrador', NULL, @now);
            INSERT dbo.CuentaRolesHistorial (IdCuenta, Rol, Accion, AsignadoPor, Fecha) VALUES (@cuenta, 'Administrador', 'Asignado', 'configuracion', @now);
            COMMIT TRANSACTION;
            SELECT @cuenta, @id;
            """;
        command.Parameters.Add("@email", SqlDbType.NVarChar, AdministradorEntorno.MaxEmail).Value = email;
        command.Parameters.Add("@hash", SqlDbType.VarBinary, 32).Value = hash;
        command.Parameters.Add("@salt", SqlDbType.VarBinary, 32).Value = salt;
        command.Parameters.Add("@iteraciones", SqlDbType.Int).Value = iteraciones;
        command.Parameters.Add("@now", SqlDbType.DateTime2).Value = ahora.UtcDateTime;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) || reader.IsDBNull(0)) return null;
        return new AdministradorEntornoCreado(reader.GetGuid(0), reader.GetInt32(1));
    }

    public async Task<bool> HayAdministradorActivoAsync(CancellationToken cancellationToken)
    {
        await using var connection = SqlCuentaRepository.Open(configuration);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT CASE WHEN EXISTS (
                SELECT 1 FROM dbo.Usuarios u JOIN dbo.UsuariosRoles ur ON ur.IdUsuario = u.IdUsuario JOIN dbo.Roles r ON r.IdRol = ur.IdRol
                WHERE u.Activo = 1 AND r.NombreRol = 'Administrador')
            OR EXISTS (
                SELECT 1 FROM dbo.Cuentas c JOIN dbo.CuentaRoles cr ON cr.IdCuenta = c.IdCuenta
                WHERE c.Estado = 'Activa' AND cr.Rol = 'Administrador')
            THEN 1 ELSE 0 END;
            """;
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) == 1;
    }
}
