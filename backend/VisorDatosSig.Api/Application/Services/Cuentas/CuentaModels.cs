namespace VisorDatosSig.Api;

/// <summary>Roles of Alerta Cruceña accounts (plan §5.3). Independent from the water-module roles in dbo.Roles.</summary>
public static class RolesAlerta
{
    public const string Ciudadano = "Ciudadano";
    public const string Validador = "Validador";
    public const string Cuadrilla = "Cuadrilla";
    public const string Administrador = "Administrador";
    public static readonly IReadOnlyList<string> Todos = [Ciudadano, Validador, Cuadrilla, Administrador];

    /// <summary>The canonical spelling of <paramref name="rol"/>, or null when it is not an Alerta role.</summary>
    public static string? Normalizar(string? rol) => Todos.FirstOrDefault(r => string.Equals(r, rol?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Values of <c>dbo.CuentaRolesHistorial.Accion</c>.</summary>
public static class AccionesRol
{
    public const string Asignado = "Asignado";
    public const string Retirado = "Retirado";
}

/// <summary>
/// Non-account values of <c>dbo.CuentaRolesHistorial.AsignadoPor</c>; otherwise it holds the IdCuenta of the administrator.
/// </summary>
public static class OrigenesRol
{
    /// <summary>Granted at sign-in from <c>AlertaCrucena:AdministradoresIniciales</c>.</summary>
    public const string Configuracion = "configuracion";
    /// <summary>The initial Ciudadano role of a new Google account and the withdrawal of all roles on account deletion.</summary>
    public const string Sistema = "sistema";
}

/// <summary>One row of the role audit history (<c>dbo.CuentaRolesHistorial</c>).</summary>
public sealed record CambioRol(string Rol, string Accion, string AsignadoPor, DateTimeOffset Fecha);

/// <summary>
/// First administrators (T10b): verified Google emails listed in <c>AlertaCrucena:AdministradoresIniciales</c>
/// (environment <c>AlertaCrucena__AdministradoresIniciales</c>), comma-separated. Removing an email does not revoke a role
/// already granted.
/// </summary>
public sealed class AdministradoresIniciales(IEnumerable<string> emails)
{
    public const string ConfigurationKey = "AlertaCrucena:AdministradoresIniciales";

    public IReadOnlySet<string> Emails { get; } = emails.Select(e => e.Trim()).Where(e => e.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static AdministradoresIniciales From(IConfiguration configuration) =>
        new((configuration[ConfigurationKey] ?? "").Split(','));

    /// <summary>True only for a verified email on the list.</summary>
    public bool Incluye(GoogleIdentity identity) =>
        identity.EmailVerified && !string.IsNullOrWhiteSpace(identity.Email) && Emails.Contains(identity.Email.Trim());
}

public static class EstadosCuenta
{
    public const string Activa = "Activa";
    public const string Suspendida = "Suspendida";
    public const string Eliminada = "Eliminada";
}

public sealed record Cuenta(
    Guid Id,
    string? GoogleSub,
    int? IdUsuarioLocal,
    string? Email,
    bool EmailVerificado,
    string? Nombre,
    string Estado,
    DateTimeOffset FechaAlta,
    DateTimeOffset? UltimoAcceso,
    DateTimeOffset? FechaEliminacion,
    IReadOnlyList<string> Roles,
    string? CodigoCuadrilla = null)
{
    public CuentaSesion Sesion() => new(Id, Nombre ?? Email ?? "Cuenta", Roles.ToArray());
}

/// <summary>Identity asserted by a validated Google ID token.</summary>
public sealed record GoogleIdentity(string Subject, string Email, bool EmailVerified, string? Name);

public sealed record PaginaCuentas(IReadOnlyList<Cuenta> Items, int Total, int Page, int PageSize);

/// <summary>The change would leave no active account with the role Administrador (T10b last-administrator guard).</summary>
public sealed class UltimoAdministradorException() : Exception("The change would leave no active Administrador account.");

/// <summary>
/// A new team member created by an administrator (T51, S27): the local user (<c>dbo.Usuarios</c>, login and initial
/// password) and the Alerta account linked to it with <paramref name="Email"/> and <paramref name="Nombre"/>.
/// </summary>
public sealed record NuevoIntegrante(string Email, string Nombre, string Login, string Clave);

public enum ResultadoIntegrante
{
    Creado,
    /// <summary>A local user with that login already exists (any letter case).</summary>
    LoginExistente,
    /// <summary>A non-deleted Alerta account with that email already exists (any letter case).</summary>
    EmailExistente
}

/// <summary>
/// «Código de cuadrilla» (T68, Sala D10): the short label of a crew on the Sala map (for example C-02), set by an
/// administrator. 1 to 8 ASCII letters, digits or hyphens, stored in upper case; unique among the accounts that have one
/// (<c>ScriptDatabase/27_Codigo_Cuadrilla.sql</c>).
/// </summary>
public static class CodigosCuadrilla
{
    public const int MaxLongitud = 8;

    /// <summary>The trimmed upper-case code, or null when <paramref name="valor"/> is not a valid code.</summary>
    public static string? Normalizar(string? valor)
    {
        var codigo = valor?.Trim().ToUpperInvariant();
        if (codigo is not { Length: >= 1 and <= MaxLongitud }) return null;
        return codigo.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-') ? codigo : null;
    }
}

public enum ResultadoCodigoCuadrilla
{
    Guardado,
    /// <summary>The account already had that code (or none, when clearing): nothing was written.</summary>
    SinCambios,
    /// <summary>The account does not exist or is deleted.</summary>
    CuentaNoEncontrada,
    /// <summary>A code can only be set on an account with the Cuadrilla role (clearing is always allowed).</summary>
    SinRolCuadrilla,
    /// <summary>Another account already has that code.</summary>
    Duplicado
}

public enum VinculoLocalResultado
{
    Vinculada,
    CuentaNoEncontrada,
    LocalVinculadaAOtraCuenta,
    CuentaVinculadaAOtroLocal
}

/// <summary>Alerta Cruceña accounts and roles (tables dbo.Cuentas and dbo.CuentaRoles, script 13).</summary>
public interface ICuentaRepository
{
    /// <summary>
    /// Finds the account with this Google <c>sub</c> or creates it with the role Ciudadano. An active account gets its
    /// email, name and last access refreshed; a suspended account is returned unchanged.
    /// </summary>
    Task<Cuenta> UpsertGoogleAsync(GoogleIdentity identity, DateTimeOffset now, CancellationToken cancellationToken);

    Task<Cuenta?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The account linked to a local (water module) user, if any (D30).</summary>
    Task<Cuenta?> FindByUsuarioLocalAsync(int idUsuarioLocal, CancellationToken cancellationToken);

    Task TouchAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Links an account to a local user. Linking the same pair again succeeds without changes.</summary>
    Task<VinculoLocalResultado> VincularLocalAsync(Guid id, int idUsuarioLocal, CancellationToken cancellationToken);

    /// <summary>
    /// Accounts that are not deleted, newest first; <paramref name="buscar"/> filters by email or name and
    /// <paramref name="rol"/> (canonical spelling) keeps only the accounts with that role.
    /// </summary>
    Task<PaginaCuentas> ListAsync(string? buscar, string? rol, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the roles of a non-deleted account. Roles kept keep their original assigner and date; added roles record
    /// <paramref name="asignadoPor"/>. Returns null when the account does not exist or is deleted.
    /// </summary>
    /// <exception cref="UltimoAdministradorException">The change removes Administrador from the last active administrator.</exception>
    Task<Cuenta?> SetRolesAsync(Guid id, IReadOnlyCollection<string> roles, Guid asignadoPor, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Last step of account deletion: removes roles, unlinks the local user and Google identity, clears email and name,
    /// sets Estado = Eliminada and FechaEliminacion. Returns false when the account does not exist or is already deleted.
    /// </summary>
    /// <exception cref="UltimoAdministradorException">The account is the last active administrator.</exception>
    Task<bool> MarcarEliminadaAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>True when the account is active, has Administrador and no other active account has it.</summary>
    Task<bool> EsUltimoAdministradorActivoAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Adds <paramref name="rol"/> to an active account, recorded in the history as assigned by
    /// <see cref="OrigenesRol.Configuracion"/>. Does nothing when the account already has it. Returns null when the
    /// account does not exist or is not active.
    /// </summary>
    Task<Cuenta?> AsignarRolPorConfiguracionAsync(Guid id, string rol, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Creates an active team account without Google, linked to <paramref name="usuarioLocal"/> and with
    /// <paramref name="roles"/> assigned by <paramref name="asignadoPor"/> (D30). Returns
    /// <see cref="VinculoLocalResultado.LocalVinculadaAOtraCuenta"/> and no account when the local user is already linked.
    /// </summary>
    Task<(VinculoLocalResultado Resultado, Cuenta? Cuenta)> CrearCuentaLocalAsync(AuthUser usuarioLocal, IReadOnlyCollection<string> roles, Guid asignadoPor, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Creates, in one transaction, the local user of <paramref name="integrante"/> (active, no water-module role, password
    /// hashed like every local user) and the active Alerta account linked to it, with its email (lower case, not
    /// verified), its name and <paramref name="roles"/> assigned by <paramref name="asignadoPor"/> (role history
    /// included). It has no Google identity: a later Google sign-in with the same verified email takes this account
    /// because it is linked to a local user (rule of <see cref="UpsertGoogleAsync"/>). Changes nothing and returns
    /// <see cref="ResultadoIntegrante.LoginExistente"/> or <see cref="ResultadoIntegrante.EmailExistente"/> on a duplicate.
    /// </summary>
    Task<(ResultadoIntegrante Resultado, Cuenta? Cuenta, int? IdUsuario)> CrearIntegranteAsync(NuevoIntegrante integrante, IReadOnlyCollection<string> roles, Guid asignadoPor, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Sets (<paramref name="codigo"/> already normalized by <see cref="CodigosCuadrilla.Normalizar"/>) or clears (null)
    /// the crew code of a non-deleted account, atomically with the uniqueness check. Setting needs the Cuadrilla role;
    /// the same value again writes nothing. Account deletion clears the code.
    /// </summary>
    Task<(ResultadoCodigoCuadrilla Resultado, Cuenta? Cuenta)> SetCodigoCuadrillaAsync(Guid id, string? codigo, CancellationToken cancellationToken);

    /// <summary>Role history of the account, oldest first; null when the account never existed (deleted accounts keep it).</summary>
    Task<IReadOnlyList<CambioRol>?> HistorialRolesAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>
/// Extension point of account deletion (D19, §14.2): every module that keeps data tied to an account registers one
/// implementation. Each step must be idempotent, because a failed deletion is retried from the start.
/// Registered: saved places, push devices, zone subscriptions and sent notifications (<see cref="SqlDatosDeCuenta"/>) and,
/// since Stage 5, <see cref="IncidentesDeCuenta"/> (sets <c>IdCuentaReportante</c> to NULL and <c>CuentaDesvinculadaEn</c>
/// on the account's incidents, keeping the incidents anonymous).
/// </summary>
public interface ICuentaDatosEliminables
{
    string Nombre { get; }
    Task EliminarAsync(Guid idCuenta, DateTimeOffset now, CancellationToken cancellationToken);
}
