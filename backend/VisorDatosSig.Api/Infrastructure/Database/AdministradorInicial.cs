using Microsoft.Data.SqlClient;

namespace VisorDatosSig.Api;

/// <summary>Storage used by <c>--create-admin</c>; the SQL implementation is <see cref="SqlAdministradorInicialStore"/>.</summary>
public interface IAdministradorInicialStore
{
    Task<bool> HayAdministradorActivoAsync(CancellationToken cancellationToken);
    /// <summary>Creates the active user with the Administrador role and every active menu; an existing login throws <see cref="LoginExistenteException"/>.</summary>
    Task CrearAsync(string login, string clave, CancellationToken cancellationToken);
}

/// <summary>The login already exists (it is never changed or reactivated).</summary>
public sealed class LoginExistenteException : Exception;

/// <summary>
/// The first water-module administrator (T35). No script creates accounts any more (S11): in Compose the account comes
/// from <c>--container-bootstrap</c> (generated password); on a database prepared with <c>--migrate-database</c> it comes
/// from <c>--create-admin &lt;login&gt;</c>, which reads the password as one line on standard input (never an argument or
/// an environment variable) and refuses while an active Administrador exists. See <c>ScriptDatabase/03_Crear_Usuario.md</c>.
/// </summary>
public static class AdministradorInicial
{
    public const string Comando = "--create-admin";

    /// <summary>Logins of the accounts that earlier versions of scripts 01 and 07 created with published passwords.</summary>
    public static readonly IReadOnlyList<string> LoginsSemilla = ["admin", "Juan", "Pedro"];

    public const string LoginInvalido = "Administrator creation refused: pass a login of 1 to 50 characters other than admin, Juan or Pedro.";
    public const string ClaveDebil = "Administrator creation refused: the password (one line on standard input) needs at least 16 characters with upper case, lower case, a digit and a symbol.";
    public const string YaHayAdministrador = "Administrator creation refused: an active Administrador already exists. Manage users from the web administration.";
    public const string LoginExistente = "Administrator creation refused: that login already exists. Choose another login.";
    public const string Fallo = "Administrator creation failed. Check ConnectionStrings:MigrationDb and that the database scripts were applied.";

    /// <summary>Every active menu option with full permissions for <c>@id</c> (also used by the container bootstrap).</summary>
    public const string MenusSql = """
        INSERT dbo.UsuarioMenu(IdUsuario,IdMenu,PuedeVer,PuedeCrear,PuedeEditar,PuedeEliminar)
        SELECT @id,m.IdMenu,1,1,1,1 FROM dbo.MenuOpciones m
        WHERE m.Estado=1 AND NOT EXISTS (SELECT 1 FROM dbo.UsuarioMenu x WHERE x.IdUsuario=@id AND x.IdMenu=m.IdMenu);
        """;

    public static bool ClaveRobusta(string? clave) =>
        !string.IsNullOrWhiteSpace(clave) && clave.Length >= 16 &&
        clave.Any(char.IsUpper) && clave.Any(char.IsLower) && clave.Any(char.IsDigit) &&
        clave.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c));

    public static bool LoginValido(string? login)
    {
        var limpio = login?.Trim() ?? "";
        return limpio.Length is >= 1 and <= 50 && !LoginsSemilla.Contains(limpio, StringComparer.OrdinalIgnoreCase);
    }

    public static CreateUserRequest Solicitud(string login, string clave) => new(login.Trim(), "Administrador", clave, ["Administrador"]);

    /// <param name="leerClave">Reads the password; called only after the login is accepted (so a refused login never waits for input).</param>
    public static async Task<int> RunAsync(IAdministradorInicialStore store, string? login, Func<string?> leerClave, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        if (!LoginValido(login)) return await Refuse(error, LoginInvalido);
        var clave = leerClave();
        if (!ClaveRobusta(clave)) return await Refuse(error, ClaveDebil);
        var limpio = login!.Trim();
        try
        {
            if (await store.HayAdministradorActivoAsync(cancellationToken)) return await Refuse(error, YaHayAdministrador);
            await store.CrearAsync(limpio, clave!, cancellationToken);
        }
        catch (LoginExistenteException) { return await Refuse(error, LoginExistente); }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Never print the exception: SQL messages may carry server or schema details.
            return await Refuse(error, Fallo);
        }
        await output.WriteLineAsync($"Administrator {limpio} created.");
        return 0;
    }

    private static async Task<int> Refuse(TextWriter error, string message)
    {
        await error.WriteLineAsync(message);
        return 1;
    }
}

/// <summary>SQL storage of <c>--create-admin</c>: reuses <see cref="UserManagementService.CreateUserAsync"/> (PBKDF2-SHA256, random salt, 100000 iterations).</summary>
public sealed class SqlAdministradorInicialStore(IConfiguration configuration) : IAdministradorInicialStore
{
    private SqlConnection Abrir()
    {
        var connectionString = configuration.GetConnectionString("MigrationDb");
        if (string.IsNullOrWhiteSpace(connectionString)) throw new ConexionNoConfiguradaException();
        return new SqlConnection(connectionString);
    }

    public async Task<bool> HayAdministradorActivoAsync(CancellationToken cancellationToken)
    {
        await using var connection = Abrir();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM dbo.Usuarios u
            JOIN dbo.UsuariosRoles ur ON ur.IdUsuario = u.IdUsuario
            JOIN dbo.Roles r ON r.IdRol = ur.IdRol
            WHERE u.Activo = 1 AND r.NombreRol = 'Administrador';
            """;
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) > 0;
    }

    public async Task CrearAsync(string login, string clave, CancellationToken cancellationToken)
    {
        await using (var check = Abrir())
        {
            await check.OpenAsync(cancellationToken);
            await using var command = check.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM dbo.Usuarios WHERE Login = @login;";
            command.Parameters.Add("@login", System.Data.SqlDbType.NVarChar, 50).Value = login;
            if (Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) > 0) throw new LoginExistenteException();
        }
        var users = new UserManagementService(configuration, Microsoft.Extensions.Logging.Abstractions.NullLogger<UserManagementService>.Instance);
        var creado = await users.CreateUserAsync(AdministradorInicial.Solicitud(login, clave), cancellationToken);
        if (creado is null || !creado.Roles.Contains("Administrador")) throw new InvalidDataException("Administrator role missing.");
        await using var connection = Abrir();
        await connection.OpenAsync(cancellationToken);
        await using var menus = connection.CreateCommand();
        menus.CommandText = AdministradorInicial.MenusSql;
        menus.Parameters.AddWithValue("@id", creado.Id);
        await menus.ExecuteNonQueryAsync(cancellationToken);
    }
}
