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
    /// or null when that triple was already recorded (never notify twice). Atomic.
    /// </summary>
    Task<long?> ReclamarAsync(string tipo, Guid idCuenta, Guid idIncidente, DateTimeOffset ahora, CancellationToken cancellationToken);

    Task RegistrarResultadoAsync(long idNotificacion, string resultado, CancellationToken cancellationToken);
}

/// <summary>H3 neighbourhood: the cells within <c>k</c> rings of a cell (H3 <c>gridDisk</c>, including the cell itself).</summary>
public interface IH3Vecindad
{
    IReadOnlySet<ulong> Disk(ulong cell, int k);
}

/// <summary>
/// TEMPORARY companion of <see cref="VecindadH3AproximadaTemporal"/>: the neighbourhood around a point, because the
/// approximation cannot work from a cell id alone. Remove together with it once a native <c>gridDisk</c> is wired.
/// </summary>
public interface IH3VecindadPorPunto
{
    IReadOnlySet<ulong> Disk(double lat, double lon, int k);
}

/// <summary>
/// TEMPORARY default of <see cref="IH3Vecindad"/> until the native <c>alerta_h3_grid_disk</c> (h3o) is wired as
/// <c>NativeH3Vecindad</c>. Approximates the k-ring disk by distance: it samples points every quarter of the res-9 centre
/// spacing (≈ 349 m, from the average res-9 hexagon area of 0.105 km²) inside a circle of radius
/// <c>k × spacing</c> around the incident point and collects their res-9 cells with <see cref="IH3Indexer"/>
/// (the same h3o cells the saved places store). It is a distance criterion, not an exact <c>gridDisk</c>: cells at the
/// edge may be included or left out. <see cref="Disk(ulong, int)"/> only supports <c>k = 0</c>.
/// </summary>
public sealed class VecindadH3AproximadaTemporal(IH3Indexer h3) : IH3Vecindad, IH3VecindadPorPunto
{
    /// <summary>Approximate distance between neighbouring res-9 centres in meters (√3 × edge of a regular hexagon of 0.1053 km²).</summary>
    public const double EspaciadoRes9M = 349;

    public IReadOnlySet<ulong> Disk(ulong cell, int k) =>
        k == 0 ? new HashSet<ulong> { cell } : throw new NotSupportedException("La aproximación temporal necesita el punto del incidente.");

    public IReadOnlySet<ulong> Disk(double lat, double lon, int k)
    {
        var celdas = new HashSet<ulong>();
        if (h3.Cell(lat, lon, IncidenteOptions.CeldaH3Resolucion) is { } propia) celdas.Add(propia);
        if (k <= 0) return celdas;
        var radio = k * EspaciadoRes9M;
        var paso = EspaciadoRes9M / 4;
        const double metrosPorGradoLat = 110_574;
        var metrosPorGradoLon = 111_320 * Math.Max(0.1, Math.Cos(lat * Math.PI / 180));
        for (var dy = -radio; dy <= radio; dy += paso)
            for (var dx = -radio; dx <= radio; dx += paso)
            {
                if (dx * dx + dy * dy > radio * radio) continue;
                if (h3.Cell(lat + dy / metrosPorGradoLat, lon + dx / metrosPorGradoLon, IncidenteOptions.CeldaH3Resolucion) is { } celda) celdas.Add(celda);
            }
        return celdas;
    }
}

/// <summary>
/// Configuration of saved places and notifications (Etapa 8). Environment names: <c>Lugares__MaxPorCuenta</c> (10),
/// <c>Notificaciones__AnillosH3</c> (k, 1; 0 to 5) and <c>Notificaciones__LoteCuentas</c> (500). Starting values, configurable,
/// not measured figures.
/// </summary>
public sealed class NotificacionOptions
{
    public const int MaxAnillosH3 = 5;
    public const int MaxNombreLugar = 100;

    public int MaxLugaresPorCuenta { get; init; } = 10;
    public int AnillosH3 { get; init; } = 1;
    public int LoteCuentas { get; init; } = 500;

    public static NotificacionOptions From(IConfiguration configuration) => new()
    {
        MaxLugaresPorCuenta = Entero(configuration, "Lugares:MaxPorCuenta", 10, 1, 1000),
        AnillosH3 = Entero(configuration, "Notificaciones:AnillosH3", 1, 0, MaxAnillosH3),
        LoteCuentas = Entero(configuration, "Notificaciones:LoteCuentas", 500, 1, 1000)
    };

    internal static int Entero(IConfiguration configuration, string key, int fallback, int min, int max) =>
        int.TryParse(configuration[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max ? value : fallback;
}
