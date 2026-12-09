using System.Globalization;

namespace VisorDatosSig.Api;

/// <summary>A row of <c>dbo.LugaresGuardados</c> (§7.2): POINT SRID 4326 (<see cref="Lat"/>/<see cref="Lon"/>) and its H3 res-9 cell.</summary>
public sealed record LugarGuardado(Guid IdLugar, Guid IdCuenta, string Nombre, double Lat, double Lon, long CeldaH3, bool RecibirAvisos, DateTimeOffset FechaAlta);

/// <summary>
/// A row of <c>dbo.DispositivosPush</c> (§7.2). <see cref="AvisosPendientes"/> (script 15) is the per-device opt-in of a
/// validator for the push of every new pending report (PT-47, D25); it only counts while the account has Validador.
/// </summary>
public sealed record DispositivoPush(Guid IdDispositivo, Guid IdCuenta, string TokenFcm, string Plataforma, DateTimeOffset FechaRegistro, DateTimeOffset? UltimoUso, bool Activo, bool AvisosPendientes);

/// <summary>Values of <c>dbo.DispositivosPush.Plataforma</c>.</summary>
public static class PlataformasPush
{
    public const string Android = "Android";
    public const string Web = "Web";
    public static string? Normalizar(string? valor) =>
        string.Equals(valor?.Trim(), Android, StringComparison.OrdinalIgnoreCase) ? Android
        : string.Equals(valor?.Trim(), Web, StringComparison.OrdinalIgnoreCase) ? Web
        : null;
}

/// <summary>Values of <c>dbo.NotificacionesEnviadas.Tipo</c>.</summary>
public static class TiposNotificacion
{
    /// <summary>A validated (or derived) incident near a saved place (PT-28, V17).</summary>
    public const string IncidenteCerca = "IncidenteCerca";
    /// <summary>A new pending report, to validators who opted in (PT-47, V27).</summary>
    public const string ReportePendiente = "ReportePendiente";
    /// <summary>A crew order assigned to the account (Etapa 7); once per (account, incident).</summary>
    public const string OrdenAsignada = "OrdenAsignada";
    /// <summary>Rain alert level change, to accounts with saved places in affected H3 cells (Etapa 8 &amp; E9.4, T26).</summary>
    public const string AlertaLluvia = "AlertaLluvia";
    /// <summary>Payload data["tipo"] for the "Cambio de estado de mi reporte" push (Etapa 8).</summary>
    public const string CambioEstadoReporte = "CambioEstadoReporte";
    /// <summary>Reporter notified that their incident became Validado (Etapa 8).</summary>
    public const string ReporteValidado = "ReporteValidado";
    /// <summary>Reporter notified that their incident became Rechazado (Etapa 8).</summary>
    public const string ReporteRechazado = "ReporteRechazado";
    /// <summary>Reporter notified that their incident became Fusionado (Etapa 8).</summary>
    public const string ReporteFusionado = "ReporteFusionado";
    /// <summary>Reporter notified that their incident became Derivado (Etapa 8).</summary>
    public const string ReporteDerivado = "ReporteDerivado";
    /// <summary>Reporter notified that their incident became Resuelto (Etapa 8).</summary>
    public const string ReporteResuelto = "ReporteResuelto";

    /// <summary>Maps an incident target state that notifies the reporter to its <c>NotificacionesEnviadas.Tipo</c> value, or null.</summary>
    public static string? PorCambioEstado(string estado) => estado switch
    {
        EstadosIncidente.Validado => ReporteValidado,
        EstadosIncidente.Rechazado => ReporteRechazado,
        EstadosIncidente.Fusionado => ReporteFusionado,
        EstadosIncidente.Derivado => ReporteDerivado,
        EstadosIncidente.Resuelto => ReporteResuelto,
        _ => null
    };

    public static bool EsCambioEstado(string tipo) => tipo is ReporteValidado or ReporteRechazado or ReporteFusionado or ReporteDerivado or ReporteResuelto;
}

/// <summary>Values of <c>dbo.NotificacionesEnviadas.Resultado</c>.</summary>
public static class ResultadosNotificacion
{
    /// <summary>Claimed, not sent yet (a crash leaves it here; it is never sent twice).</summary>
    public const string Pendiente = "Pendiente";
    public const string Enviado = "Enviado";
    public const string SinDispositivos = "SinDispositivos";
    public const string Fallido = "Fallido";
    /// <summary>FCM is not configured (<c>Fcm__CredentialsFile</c>, <c>Fcm__ProjectId</c>): logged no-op.</summary>
    public const string NoConfigurado = "NoConfigurado";
}

/// <summary>Saved places (<c>13_cuentas.sql</c>). Every method is scoped to one account except the zone query.</summary>
public interface ILugarRepository
{
    /// <summary>The account's places, oldest first.</summary>
    Task<IReadOnlyList<LugarGuardado>> ListarDeCuentaAsync(Guid idCuenta, CancellationToken cancellationToken);

    /// <summary>Stores the place unless the account already has <paramref name="maximo"/> places (then false, nothing stored). Atomic.</summary>
    Task<bool> AgregarAsync(LugarGuardado lugar, int maximo, CancellationToken cancellationToken);

    /// <summary>Deletes a place of the account (and its zone subscriptions); false when it is not the account's or does not exist.</summary>
    Task<bool> EliminarAsync(Guid idCuenta, Guid idLugar, CancellationToken cancellationToken);

    /// <summary>
    /// Changes the name and/or <c>RecibirAvisos</c> (null keeps the value) of a place of the account; id, point, cell and
    /// date stay. Null when it is not the account's or does not exist.
    /// </summary>
    Task<LugarGuardado?> ActualizarAsync(Guid idCuenta, Guid idLugar, string? nombre, bool? recibirAvisos, CancellationToken cancellationToken);

    /// <summary>Distinct active accounts with at least one place with <c>RecibirAvisos</c> whose cell is in <paramref name="celdas"/>.</summary>
    Task<IReadOnlyList<Guid>> ListarCuentasConAvisosEnCeldasAsync(IReadOnlyCollection<long> celdas, CancellationToken cancellationToken);
}

/// <summary>Push devices (<c>13_cuentas.sql</c> + <c>15_Notificaciones.sql</c>). <c>TokenFcm</c> is unique.</summary>
public interface IDispositivoPushRepository
{
    /// <summary>
    /// Registers <paramref name="token"/> for the account. A token already stored (any account) moves to this account,
    /// becomes active again and keeps its id; <c>Creado</c> is false then. Atomic.
    /// </summary>
    Task<(DispositivoPush Dispositivo, bool Creado)> RegistrarAsync(Guid idCuenta, string token, string plataforma, bool avisosPendientes, DateTimeOffset ahora, CancellationToken cancellationToken);

    /// <summary>Deletes a device of the account; false when it is not the account's or does not exist.</summary>
    Task<bool> EliminarAsync(Guid idCuenta, Guid idDispositivo, CancellationToken cancellationToken);

    /// <summary>Sets <c>Activo = 0</c> on a device of the account (logout); false when it is not the account's or does not exist.</summary>
    Task<bool> DesactivarDeCuentaAsync(Guid idCuenta, Guid idDispositivo, CancellationToken cancellationToken);

    /// <summary>Active devices of the given accounts.</summary>
    Task<IReadOnlyList<DispositivoPush>> ListarActivosDeCuentasAsync(IReadOnlyCollection<Guid> cuentas, CancellationToken cancellationToken);

    /// <summary>Active devices with <c>AvisosPendientes</c> of active accounts that have the role Validador.</summary>
    Task<IReadOnlyList<DispositivoPush>> ListarActivosDeValidadoresAsync(CancellationToken cancellationToken);

    /// <summary>Sets <c>Activo = 0</c> (FCM answered UNREGISTERED, §14.2).</summary>
    Task DesactivarAsync(IReadOnlyCollection<Guid> dispositivos, CancellationToken cancellationToken);

    /// <summary>Sets <c>UltimoUso</c> after a successful send.</summary>
    Task MarcarUsoAsync(IReadOnlyCollection<Guid> dispositivos, DateTimeOffset ahora, CancellationToken cancellationToken);
}

/// <summary>Sent notifications (<c>dbo.NotificacionesEnviadas</c>), deduplicated per type, account and incident.</summary>
public interface INotificacionRepository
{
    /// <summary>
    /// Records (<paramref name="tipo"/>, account, incident) with <see cref="ResultadosNotificacion.Pendiente"/> and returns its id,
    /// or null when that triple was already recorded (never notify twice). A row whose result is
    /// <see cref="ResultadosNotificacion.Fallido"/> is claimed again (back to Pendiente, same id) for the outbox retry. Atomic.
    /// </summary>
    Task<long?> ReclamarAsync(string tipo, Guid idCuenta, Guid idIncidente, DateTimeOffset ahora, CancellationToken cancellationToken);

    /// <summary>
    /// Records (<paramref name="tipo"/>, account) with <c>IdIncidente = NULL</c> (e.g. <c>AlertaLluvia:&lt;id&gt;</c>)
    /// and returns its id, or null when already claimed; a Fallido row is claimed again, like <see cref="ReclamarAsync"/>. Atomic.
    /// </summary>
    Task<long?> ReclamarSinIncidenteAsync(string tipo, Guid idCuenta, DateTimeOffset ahora, CancellationToken cancellationToken);

    Task RegistrarResultadoAsync(long idNotificacion, string resultado, CancellationToken cancellationToken);
}

/// <summary>H3 neighbourhood: the cells within <c>k</c> rings of a cell (H3 <c>gridDisk</c>, including the cell itself).</summary>
public interface IH3Vecindad
{
    IReadOnlySet<ulong> Disk(ulong cell, int k);
}

/// <summary>
/// Default <see cref="IH3Vecindad"/>: the exact H3 <c>gridDisk</c> of alerta-core (<c>alerta_h3_grid_disk</c>, h3o), the same
/// H3 that computes the cells of incidents and saved places (<see cref="NativeH3Indexer"/>). An invalid cell or a
/// <c>k</c> outside 0..<see cref="AlertaCore.AlertaH3.GridDiskMaxK"/> gives an empty zone (nobody is notified) instead of failing.
/// </summary>
public sealed class NativeH3Vecindad : IH3Vecindad
{
    public IReadOnlySet<ulong> Disk(ulong cell, int k)
    {
        try
        {
            return AlertaCore.AlertaH3.GridDisk(cell, k).ToHashSet();
        }
        catch (AlertaCore.AlertaException)
        {
            return new HashSet<ulong>();
        }
    }
}

/// <summary>
/// Configuration of saved places and notifications (Etapa 8). Environment names: <c>Lugares__MaxPorCuenta</c> (10),
/// <c>Notificaciones__AnillosH3</c> (k, 1; 0 to 5), <c>Notificaciones__LoteCuentas</c> (500) and the outbox
/// <c>Notificaciones__Outbox__*</c> (T30). Starting values, configurable, not measured figures.
/// </summary>
public sealed class NotificacionOptions
{
    public const int MaxAnillosH3 = 5;
    public const int MaxNombreLugar = 100;

    public int MaxLugaresPorCuenta { get; init; } = 10;
    public int AnillosH3 { get; init; } = 1;
    public int LoteCuentas { get; init; } = 500;

    /// <summary>Outbox (T30): attempts per notification before it is marked Fallido (<c>Notificaciones__Outbox__MaxIntentos</c>, 8).</summary>
    public int OutboxMaxIntentos { get; init; } = 8;
    /// <summary>First retry wait, doubled each attempt up to one hour (<c>Notificaciones__Outbox__RetrasoBaseSegundos</c>, 30).</summary>
    public TimeSpan OutboxRetrasoBase { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>How often the dispatcher looks at the outbox without being woken (<c>Notificaciones__Outbox__IntervaloSegundos</c>, 15).</summary>
    public TimeSpan OutboxIntervalo { get; init; } = TimeSpan.FromSeconds(15);
    /// <summary>Days a finished row is kept before it is deleted (<c>Notificaciones__Outbox__DiasConservacion</c>, 7).</summary>
    public TimeSpan OutboxConservacion { get; init; } = TimeSpan.FromDays(7);

    public static NotificacionOptions From(IConfiguration configuration) => new()
    {
        MaxLugaresPorCuenta = Entero(configuration, "Lugares:MaxPorCuenta", 10, 1, 1000),
        AnillosH3 = Entero(configuration, "Notificaciones:AnillosH3", 1, 0, MaxAnillosH3),
        LoteCuentas = Entero(configuration, "Notificaciones:LoteCuentas", 500, 1, 1000),
        OutboxMaxIntentos = Entero(configuration, "Notificaciones:Outbox:MaxIntentos", 8, 1, 50),
        OutboxRetrasoBase = TimeSpan.FromSeconds(Entero(configuration, "Notificaciones:Outbox:RetrasoBaseSegundos", 30, 1, 3600)),
        OutboxIntervalo = TimeSpan.FromSeconds(Entero(configuration, "Notificaciones:Outbox:IntervaloSegundos", 15, 1, 3600)),
        OutboxConservacion = TimeSpan.FromDays(Entero(configuration, "Notificaciones:Outbox:DiasConservacion", 7, 1, 365))
    };

    internal static int Entero(IConfiguration configuration, string key, int fallback, int min, int max) =>
        int.TryParse(configuration[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max ? value : fallback;
}
