namespace VisorDatosSig.Api;

/// <summary>Kinds of crew order (§7.4); values of <c>dbo.OrdenesCuadrilla.Tipo</c>.</summary>
public static class TiposOrden
{
    /// <summary>From a validated drainage incident (Etapa 7).</summary>
    public const string Correctiva = "Correctiva";
    /// <summary>Reserved for the rain alert (Etapa 9.4, T26); <c>POST /api/cuadrillas/ordenes</c> rejects it for now (422).</summary>
    public const string Preventiva = "Preventiva";
    public static readonly IReadOnlyList<string> Todos = [Correctiva, Preventiva];
    public static string? Normalizar(string? valor) => Todos.FirstOrDefault(t => string.Equals(t, valor?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// States of a crew order; values of <c>dbo.OrdenesCuadrilla.Estado</c>. Open: <see cref="Asignada"/> (waiting for the
/// crew) and <see cref="Observada"/> (the last execution was NoResuelto or Observado: the order stays open for another
/// execution, a reassignment or a cancellation). Final: <see cref="Completada"/> (an execution Resuelto) and
/// <see cref="Cancelada"/> (by a validator, or because the crew account was deleted).
/// </summary>
public static class EstadosOrden
{
    public const string Asignada = "Asignada";
    public const string Observada = "Observada";
    public const string Completada = "Completada";
    public const string Cancelada = "Cancelada";
    public static readonly IReadOnlyList<string> Todos = [Asignada, Observada, Completada, Cancelada];
    public static readonly IReadOnlyList<string> Abiertos = [Asignada, Observada];
    public static string? Normalizar(string? valor) => Todos.FirstOrDefault(e => string.Equals(e, valor?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Priority of an order; values of <c>dbo.OrdenesCuadrilla.Prioridad</c>.</summary>
public static class PrioridadesOrden
{
    public const string Alta = "Alta";
    public const string Media = "Media";
    public const string Baja = "Baja";
    public static readonly IReadOnlyList<string> Todas = [Alta, Media, Baja];
    public static string? Normalizar(string? valor) => Todas.FirstOrDefault(p => string.Equals(p, valor?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Result of a crew execution (Etapa 7); values of <c>dbo.EjecucionesCuadrilla.Resultado</c>.</summary>
public static class ResultadosEjecucion
{
    public const string Resuelto = "Resuelto";
    public const string NoResuelto = "NoResuelto";
    public const string Observado = "Observado";
    public static readonly IReadOnlyList<string> Todos = [Resuelto, NoResuelto, Observado];
    public static string? Normalizar(string? valor) => Todos.FirstOrDefault(r => string.Equals(r, valor?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The order state after an execution: Resuelto completes the order; the others leave it open (Observada).</summary>
    public static string EstadoOrden(string resultado) => resultado == Resuelto ? EstadosOrden.Completada : EstadosOrden.Observada;
}

/// <summary>A row of <c>dbo.OrdenesCuadrilla</c> (§7.4). <see cref="IdCuenta"/> is NULL after the crew account was deleted.</summary>
public sealed record OrdenCuadrilla(
    Guid IdOrden,
    Guid? IdIncidente,
    Guid? IdCuenta,
    string Tipo,
    string Estado,
    string Prioridad,
    string? Indicaciones,
    Guid? IdAsignadoPor,
    DateTimeOffset FechaAsignacion,
    DateTimeOffset? FechaCierre = null,
    string? UltimoResultado = null,
    DateTimeOffset? CuentaDesvinculadaEn = null)
{
    public bool Abierta => EstadosOrden.Abiertos.Contains(Estado);
}

/// <summary>
/// A row of <c>dbo.EjecucionesCuadrilla</c> (§7.4). <see cref="ClaveIdempotencia"/> is unique per crew account;
/// <see cref="HashSolicitud"/> is the SHA-256 of the parsed request, to tell a retry from another execution.
/// <see cref="Lat"/>/<see cref="Lon"/> are the GPS POINT of <c>Geom</c> (SRID 4326), both or none.
/// </summary>
public sealed record EjecucionCuadrilla(
    Guid IdEjecucion,
    Guid IdOrden,
    Guid? IdCuenta,
    string ClaveIdempotencia,
    string HashSolicitud,
    string Resultado,
    string? Observacion,
    string? FotoClave,
    DateTimeOffset? FotoEliminadaEn,
    double? Lat,
    double? Lon,
    DateTimeOffset FechaDispositivo,
    DateTimeOffset FechaRecepcion,
    DateTimeOffset? CuentaDesvinculadaEn = null)
{
    public bool TieneFoto => FotoClave is not null && FotoEliminadaEn is null;
}

/// <summary>Filters of <c>GET /api/cuadrillas/ordenes</c>. Empty <see cref="Estados"/> means any; dates filter FechaAsignacion (desde inclusive, hasta exclusive).</summary>
public sealed record FiltroOrdenes(IReadOnlyCollection<string> Estados, Guid? IdCuenta, DateTimeOffset? Desde, DateTimeOffset? Hasta, int Page, int PageSize);

public sealed record PaginaOrdenes(IReadOnlyList<OrdenCuadrilla> Items, int Total, int Page, int PageSize);

/// <summary>
/// A crew a validator can assign an order to (<c>GET /api/cuadrillas/cuentas</c>, T23): an active account with the Cuadrilla
/// role, its display name and how many open orders (Asignada or Observada) it holds. No email or other personal data.
/// </summary>
public sealed record CuadrillaDisponible(Guid IdCuenta, string? Nombre, int OrdenesAbiertas, string? Codigo = null);

public enum ResultadoRegistroEjecucion
{
    /// <summary>Stored together with the order (and, for Resuelto, the incident and its restrictions) in one transaction.</summary>
    Creada,
    /// <summary>The account already used the key: nothing stored; <see cref="RegistroEjecucion.Ejecucion"/> is the stored one.</summary>
    Repetida,
    /// <summary>The order does not exist or is not assigned to the account (404, without telling which).</summary>
    NoEncontrada,
    /// <summary>The order is Completada or Cancelada (409).</summary>
    Cerrada
}

/// <summary>
/// The incident transition an execution Resuelto applies in the same transaction: from any of <see cref="EstadosOrigen"/>
/// to <see cref="EstadoDestino"/> (<see cref="MaquinaEstadosIncidente"/>, action Resolver), lifting the incident's active
/// restrictions. An incident in another state (already closed) is left as is.
/// </summary>
public sealed record CierreIncidente(IReadOnlyCollection<string> EstadosOrigen, string EstadoDestino)
{
    public static CierreIncidente Resolver { get; } = new(
        MaquinaEstadosIncidente.Todas.Where(t => t.Accion == AccionIncidente.Resolver).Select(t => t.Desde).ToArray(),
        EstadosIncidente.Resuelto);
}

/// <summary>
/// Outcome of <see cref="ICuadrillaRepository.RegistrarEjecucionAsync"/>. <see cref="EstadoIncidenteAnterior"/> is set only
/// when the transaction resolved the incident; <see cref="RestriccionesLevantadas"/> are the restrictions it took out of service.
/// </summary>
public sealed record RegistroEjecucion(
    ResultadoRegistroEjecucion Estado,
    EjecucionCuadrilla? Ejecucion,
    OrdenCuadrilla? Orden,
    string? EstadoIncidenteAnterior = null,
    IReadOnlyList<long>? RestriccionesLevantadas = null);

/// <summary>Crew orders and executions (<c>ScriptDatabase/17_Cuadrillas.sql</c>).</summary>
public interface ICuadrillaRepository
{
    /// <summary>Stores the order unless its incident already has an open order: then nothing is stored and that order is returned. Atomic.</summary>
    Task<OrdenCuadrilla?> InsertarOrdenAsync(OrdenCuadrilla orden, CancellationToken cancellationToken);

    Task<OrdenCuadrilla?> ObtenerOrdenAsync(Guid idOrden, CancellationToken cancellationToken);

    /// <summary>Newest assignment first.</summary>
    Task<PaginaOrdenes> ListarOrdenesAsync(FiltroOrdenes filtro, CancellationToken cancellationToken);

    /// <summary>Active accounts with the Cuadrilla role and their open orders (Asignada, Observada), sorted by name then id.</summary>
    Task<IReadOnlyList<CuadrillaDisponible>> ListarCuadrillasAsync(CancellationToken cancellationToken);

    /// <summary>Orders of a crew account in the given states (any when empty), newest assignment first.</summary>
    Task<IReadOnlyList<OrdenCuadrilla>> ListarDeCuentaAsync(Guid idCuenta, IReadOnlyCollection<string> estados, CancellationToken cancellationToken);

    /// <summary>
    /// Writes Estado, IdCuenta, FechaAsignacion, FechaCierre and Prioridad of <paramref name="orden"/> only if the stored order
    /// still has <paramref name="estadoEsperado"/> and <paramref name="cuentaEsperada"/>; false otherwise.
    /// </summary>
    Task<bool> ActualizarOrdenAsync(OrdenCuadrilla orden, string estadoEsperado, Guid? cuentaEsperada, CancellationToken cancellationToken);

    /// <summary>Executions of an order, oldest first.</summary>
    Task<IReadOnlyList<EjecucionCuadrilla>> ListarEjecucionesAsync(Guid idOrden, CancellationToken cancellationToken);

    Task<EjecucionCuadrilla?> ObtenerEjecucionAsync(Guid idEjecucion, CancellationToken cancellationToken);

    /// <summary>
    /// In one locked transaction: if the account already used the key → <see cref="ResultadoRegistroEjecucion.Repetida"/>;
    /// if the order does not exist or is not the account's → NoEncontrada; if it is closed → Cerrada; otherwise inserts the
    /// execution, sets the order to <paramref name="estadoOrden"/> (with FechaCierre when final) and, with
    /// <paramref name="cierre"/>, resolves the order's incident and lifts its active restrictions. Two simultaneous calls
    /// with the same account and key store one execution.
    /// </summary>
    Task<RegistroEjecucion> RegistrarEjecucionAsync(EjecucionCuadrilla ejecucion, string estadoOrden, CierreIncidente? cierre, CancellationToken cancellationToken);

    /// <summary>Executions with a photo not deleted yet and <c>FechaRecepcion &lt;= limite</c>, oldest first.</summary>
    Task<IReadOnlyList<FotoVencida>> ListarFotosVencidasAsync(DateTimeOffset limite, int maximo, CancellationToken cancellationToken);

    /// <summary>Sets <c>FotoEliminadaEn</c> only if still NULL; the execution row stays.</summary>
    Task<bool> MarcarFotoEliminadaAsync(Guid idEjecucion, DateTimeOffset ahora, CancellationToken cancellationToken);

    /// <summary>
    /// Account deletion (D19): open orders of the account become Cancelada; every order and execution of the account gets
    /// <c>IdCuenta = NULL</c> and <c>CuentaDesvinculadaEn</c>. Rows, results, observations and photos stay (anonymous). Idempotent.
    /// </summary>
    Task DesvincularCuentaAsync(Guid idCuenta, DateTimeOffset ahora, CancellationToken cancellationToken);
}

/// <summary>Hook for the notifications module: a crew account received an order (new or reassigned). Must not throw.</summary>
public interface IOrdenCuadrillaObservador
{
    Task OrdenAsignadaAsync(OrdenCuadrilla orden, Incidente? incidente, TipoIncidente? tipo, CancellationToken cancellationToken);
}

/// <summary>Fixed values of the crew module (no configuration keys).</summary>
public static class CuadrillaOptions
{
    /// <summary>Codes of <c>dbo.TiposIncidente</c> whose validated incidents generate crew orders (Etapa 7: sumidero o canal).</summary>
    public static readonly IReadOnlyList<string> CodigosTiposConOrden = ["SumideroTapado", "CanalDesbordado"];
    public const int MaxObservacion = 500;
    public const int MaxIndicaciones = 500;
}
