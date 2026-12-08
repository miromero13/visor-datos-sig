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
    IReadOnlyList<string> Roles)
{
    public CuentaSesion Sesion() => new(Id, Nombre ?? Email ?? "Cuenta", Roles.ToArray());
}

/// <summary>Identity asserted by a validated Google ID token.</summary>
public sealed record GoogleIdentity(string Subject, string Email, bool EmailVerified, string? Name);

public sealed record PaginaCuentas(IReadOnlyList<Cuenta> Items, int Total, int Page, int PageSize);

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

    /// <summary>Accounts that are not deleted, newest first; <paramref name="buscar"/> filters by email or name.</summary>
    Task<PaginaCuentas> ListAsync(string? buscar, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the roles of a non-deleted account. Roles kept keep their original assigner and date; added roles record
    /// <paramref name="asignadoPor"/>. Returns null when the account does not exist or is deleted.
    /// </summary>
    Task<Cuenta?> SetRolesAsync(Guid id, IReadOnlyCollection<string> roles, Guid asignadoPor, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Last step of account deletion: removes roles, unlinks the local user and Google identity, clears email and name,
    /// sets Estado = Eliminada and FechaEliminacion. Returns false when the account does not exist or is already deleted.
    /// </summary>
    Task<bool> MarcarEliminadaAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>
/// Extension point of account deletion (D19, §14.2): every module that keeps data tied to an account registers one
/// implementation. Each step must be idempotent, because a failed deletion is retried from the start.
/// Registered today: saved places, push devices, zone subscriptions and sent notifications (<see cref="SqlDatosDeCuenta"/>).
/// Stage 5 adds the incident step: set <c>IdCuentaReportante</c> to NULL and <c>CuentaDesvinculadaEn</c> on the
/// account's incidents, keeping the incidents (anonymous).
/// </summary>
public interface ICuentaDatosEliminables
{
    string Nombre { get; }
    Task EliminarAsync(Guid idCuenta, DateTimeOffset now, CancellationToken cancellationToken);
}
