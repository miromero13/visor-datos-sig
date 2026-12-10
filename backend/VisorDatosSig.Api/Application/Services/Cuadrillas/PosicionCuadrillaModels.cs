namespace VisorDatosSig.Api;

/// <summary>Values of <c>turno</c> in <c>POST /api/cuadrillas/posicion</c> and of <c>dbo.PosicionesCuadrilla.Turno</c> (C7).</summary>
public static class TurnosCuadrilla
{
    /// <summary>The crew is on shift and shares its position.</summary>
    public const string Activo = "activo";
    /// <summary>The crew ended its shift: it is no longer listed in <c>GET /api/cuadrillas/en-turno</c>.</summary>
    public const string Fin = "fin";
    public static readonly IReadOnlyList<string> Todos = [Activo, Fin];
    public static string? Normalizar(string? valor) => Todos.FirstOrDefault(t => string.Equals(t, valor?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>State of a crew in <c>GET /api/cuadrillas/en-turno</c> (C7, plan Sala fase 5).</summary>
public static class EstadosCuadrillaEnTurno
{
    /// <summary>Recent position and at least one open order (Asignada or Observada).</summary>
    public const string EnRuta = "EnRuta";
    /// <summary>Recent position and no open order.</summary>
    public const string EnTurno = "EnTurno";
    /// <summary>The last position is older than <see cref="PosicionCuadrillaOptions.SinConexionTras"/>.</summary>
    public const string SinConexion = "SinConexion";
}

/// <summary>Hub events of the crew GPS (C7). Sent only to the Validador and Administrador groups of <see cref="OperacionHub"/>.</summary>
public static class EventosPosicionCuadrilla
{
    /// <summary>A crew stored a new position; payload: the same item as <c>GET /api/cuadrillas/en-turno</c>.</summary>
    public const string PosicionCuadrillaActualizada = "PosicionCuadrillaActualizada";
    /// <summary>A crew ended its shift; payload: <c>{ idCuenta }</c>.</summary>
    public const string TurnoCuadrillaTerminado = "TurnoCuadrillaTerminado";
}

/// <summary>A row of <c>dbo.PosicionesCuadrilla</c> (script 24). <see cref="FechaRecepcion"/> is the server time.</summary>
public sealed record PosicionCuadrilla(
    Guid IdCuenta,
    double Lat,
    double Lon,
    double? PrecisionM,
    double? RumboGrados,
    double? VelocidadMs,
    DateTimeOffset FechaDispositivo,
    DateTimeOffset FechaRecepcion,
    int EjecucionesEnCola,
    string Turno);

/// <summary>The last stored position of a crew on shift, with the name and the crew code (T68, D10) of its account.</summary>
public sealed record UltimaPosicionCuadrilla(Guid IdCuenta, string? Nombre, double Lat, double Lon, DateTimeOffset FechaRecepcion, int EjecucionesEnCola, string? Codigo = null);

/// <summary>An item of <c>GET /api/cuadrillas/en-turno</c> and the payload of <see cref="EventosPosicionCuadrilla.PosicionCuadrillaActualizada"/>.</summary>
public sealed record CuadrillaEnTurno(
    Guid IdCuenta,
    string? Nombre,
    double Lat,
    double Lon,
    DateTimeOffset UltimaPosicionEn,
    int EjecucionesEnCola,
    string Estado,
    int OrdenesAbiertas,
    Guid? IdOrdenEnCurso,
    string? Codigo);

/// <summary>Crew positions (<c>ScriptDatabase/24_Cuadrillas_Posiciones.sql</c>).</summary>
public interface IPosicionCuadrillaRepository
{
    /// <summary>
    /// Stores <paramref name="posicion"/> unless it is <see cref="TurnosCuadrilla.Activo"/> and the account already has a
    /// point with <c>FechaRecepcion &gt; posicion.FechaRecepcion - intervaloMinimo</c>; a <see cref="TurnosCuadrilla.Fin"/>
    /// point is always stored. Atomic per account. Returns whether it was stored.
    /// </summary>
    Task<bool> RegistrarAsync(PosicionCuadrilla posicion, TimeSpan intervaloMinimo, CancellationToken cancellationToken);

    /// <summary>
    /// The last point of every active account with the Cuadrilla role (of <paramref name="idCuenta"/> only, when given)
    /// whose last point has <c>FechaRecepcion &gt;= desde</c> and <see cref="TurnosCuadrilla.Activo"/>; sorted by name then id.
    /// </summary>
    Task<IReadOnlyList<UltimaPosicionCuadrilla>> ListarEnTurnoAsync(DateTimeOffset desde, Guid? idCuenta, CancellationToken cancellationToken);

    /// <summary>Deletes the points with <c>FechaRecepcion &lt; limite</c>; returns how many.</summary>
    Task<int> PurgarAsync(DateTimeOffset limite, CancellationToken cancellationToken);

    /// <summary>Deletes every point of the account (account deletion, D19). Idempotent.</summary>
    Task BorrarDeCuentaAsync(Guid idCuenta, CancellationToken cancellationToken);
}

/// <summary>
/// Crew GPS settings (C7, D1). Only <see cref="RetencionHoras"/> is configurable:
/// <c>Cuadrillas__RetencionPosicionesHoras</c> (whole hours, 1 to 720; default 24).
/// </summary>
public sealed class PosicionCuadrillaOptions
{
    public const int RetencionHorasPorDefecto = 24;

    /// <summary>At most one stored point per account in this interval; extra points answer 204 and are ignored.</summary>
    public static readonly TimeSpan IntervaloMinimo = TimeSpan.FromSeconds(5);
    /// <summary>A crew is listed while its last point is at most this old (and its shift did not end).</summary>
    public static readonly TimeSpan VentanaEnTurno = TimeSpan.FromHours(12);
    /// <summary>A crew whose last point is older than this is <see cref="EstadosCuadrillaEnTurno.SinConexion"/>.</summary>
    public static readonly TimeSpan SinConexionTras = TimeSpan.FromSeconds(120);
    /// <summary>Largest accepted clock skew: a <c>fechaDispositivo</c> further in the future is rejected.</summary>
    public static readonly TimeSpan DesfaseMaximo = TimeSpan.FromMinutes(5);
    /// <summary>The purge job runs this often; the first pass runs one interval after start.</summary>
    public static readonly TimeSpan IntervaloPurga = TimeSpan.FromMinutes(10);

    public int RetencionHoras { get; init; } = RetencionHorasPorDefecto;
    public TimeSpan Retencion => TimeSpan.FromHours(RetencionHoras);

    public static PosicionCuadrillaOptions From(IConfiguration configuration) => new()
    {
        RetencionHoras = NotificacionOptions.Entero(configuration, "Cuadrillas:RetencionPosicionesHoras", RetencionHorasPorDefecto, 1, 720)
    };
}
