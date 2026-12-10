using System.Globalization;

namespace VisorDatosSig.Api;

/// <summary>
/// Configuration of the Sala de situación API (S30 C5, C6). Environment name: <c>Sala__RetencionEventosHoras</c> (hours a
/// stored hub event is kept; default 48, from 6 to 8760 so the 6-hour feed is always complete).
/// </summary>
public sealed class SalaOptions
{
    public const int RetencionPorDefecto = 48;
    public const int RetencionMinima = 6;
    public const int RetencionMaxima = 8760;

    /// <summary>How often the hosted job deletes the events older than the retention.</summary>
    public static readonly TimeSpan IntervaloPurga = TimeSpan.FromHours(1);

    public int RetencionEventosHoras { get; init; } = RetencionPorDefecto;

    /// <summary>Events that occurred before this instant are deleted.</summary>
    public DateTimeOffset CorteRetencion(DateTimeOffset ahora) => ahora.AddHours(-RetencionEventosHoras);

    public static SalaOptions From(IConfiguration configuration) => new()
    {
        RetencionEventosHoras = int.TryParse(configuration["Sala:RetencionEventosHoras"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var horas)
                                && horas is >= RetencionMinima and <= RetencionMaxima
            ? horas
            : RetencionPorDefecto
    };
}

/// <summary>A hub publication to store: the event name, the JSON the hub sent, its audience and, for one person, the account.</summary>
public sealed record NuevoEventoOperacion(DateTimeOffset OcurridoEn, string Tipo, string Datos, IReadOnlyList<string> Roles, Guid? IdCuenta);

/// <summary>A row of <c>dbo.EventosOperacion</c> as served by <c>GET /api/sala/eventos</c>.</summary>
public sealed record EventoOperacionGuardado(long Id, DateTimeOffset OcurridoEn, string Tipo, string Datos);

/// <summary>Storage of <c>dbo.EventosOperacion</c> (script 23).</summary>
public interface IEventosOperacionRepository
{
    Task InsertarAsync(NuevoEventoOperacion evento, CancellationToken cancellationToken);

    /// <summary>
    /// Events at or after <paramref name="desde"/> that a reader with <paramref name="roles"/> and account
    /// <paramref name="idCuenta"/> could have received over the hub (<see cref="AudienciaEvento.Visible"/>), newest first.
    /// </summary>
    Task<IReadOnlyList<EventoOperacionGuardado>> ListarAsync(DateTimeOffset desde, int maximo, IReadOnlyCollection<string> roles, Guid idCuenta, CancellationToken cancellationToken);

    /// <summary>Deletes the events that occurred before <paramref name="antes"/>; returns how many.</summary>
    Task<int> BorrarAnterioresAsync(DateTimeOffset antes, CancellationToken cancellationToken);
}

/// <summary>Who could have received a stored event: the same audience rule as <see cref="SignalROperacionEventos"/>.</summary>
public static class AudienciaEvento
{
    /// <summary>A role of the reader is in the audience and, for an event to one account, the reader is that account.</summary>
    public static bool Visible(IReadOnlyCollection<string> rolesEvento, Guid? cuentaEvento, IReadOnlyCollection<string> rolesLector, Guid lector) =>
        rolesEvento.Any(rolesLector.Contains) && (cuentaEvento is null || cuentaEvento == lector);

    /// <summary><c>,Validador,Administrador,</c>: every role between commas, so a <c>LIKE '%,Rol,%'</c> finds it.</summary>
    public static string Codificar(IEnumerable<string> roles) => "," + string.Join(",", roles) + ",";

    public static IReadOnlyList<string> Decodificar(string roles) => roles.Split(',', StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>An incident of the timeline (S30 C6): its moments and its current state.</summary>
public sealed record IncidenteLinea(
    Guid Id,
    string Codigo,
    int IdTipo,
    string Estado,
    double Lat,
    double Lon,
    DateTimeOffset ReportadoEn,
    DateTimeOffset? ValidadoEn,
    DateTimeOffset? CerradoEn);

/// <summary>
/// The interval of a restriction (S30 C6). <see cref="Hasta"/> is when it really ended: its planned end or, when it was
/// taken out of service earlier, that moment; null while it lasts until resolved.
/// </summary>
public sealed record RestriccionLinea(long Id, Guid? IdIncidente, string Tipo, long IdTramo, int IdInstantanea, DateTimeOffset Desde, DateTimeOffset? Hasta);

/// <summary>Reads of the timeline over <c>dbo.Incidentes</c> (script 14) and <c>dbo.RestriccionesTramo</c> (script 12).</summary>
public interface ILineaTiempoRepository
{
    /// <summary>Incidents reported at or before <paramref name="hasta"/> that were not closed before <paramref name="desde"/>.</summary>
    Task<IReadOnlyList<IncidenteLinea>> ListarIncidentesAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken cancellationToken);

    /// <summary>Restrictions whose interval overlaps the window (started at or before <paramref name="hasta"/>, not ended before <paramref name="desde"/>).</summary>
    Task<IReadOnlyList<RestriccionLinea>> ListarRestriccionesAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken cancellationToken);
}

/// <summary>A 10-minute bucket of the timeline histogram and the reports received in it.</summary>
public sealed record CubetaLinea(DateTimeOffset Inicio, int Reportes);

/// <summary>Histogram of the timeline (S30 C6).</summary>
public static class LineaTiempo
{
    public static readonly TimeSpan Cubeta = TimeSpan.FromMinutes(10);

    /// <summary>
    /// 10-minute buckets aligned to the clock from the one that holds <paramref name="desde"/> up to the one that holds
    /// <paramref name="hasta"/> (excluded when <paramref name="hasta"/> is exactly a boundary), each with the reports made
    /// in it and inside the window <c>[desde, hasta]</c>.
    /// </summary>
    public static IReadOnlyList<CubetaLinea> Cubetas(DateTimeOffset desde, DateTimeOffset hasta, IEnumerable<DateTimeOffset> reportes)
    {
        var inicio = new DateTimeOffset(desde.UtcTicks - desde.UtcTicks % Cubeta.Ticks, TimeSpan.Zero);
        var cantidad = (int)Math.Max(1, Math.Ceiling((hasta - inicio) / Cubeta));
        var conteo = new int[cantidad];
        foreach (var r in reportes)
        {
            if (r < desde || r > hasta) continue;
            var i = (int)((r - inicio) / Cubeta);
            conteo[Math.Min(i, cantidad - 1)]++;
        }
        return Enumerable.Range(0, cantidad).Select(i => new CubetaLinea(inicio + i * Cubeta, conteo[i])).ToList();
    }
}

/// <summary>A checked timeline window, or the error to answer with (400).</summary>
public sealed record ResultadoVentana(DateTimeOffset Desde, DateTimeOffset Hasta, string? Error)
{
    public (DateTimeOffset Desde, DateTimeOffset Hasta) Ventana => (Desde, Hasta);
}

/// <summary>Query windows of the Sala endpoints (S30 C5, C6): at most the last 6 hours.</summary>
public static class VentanaSala
{
    public static readonly TimeSpan Maxima = TimeSpan.FromHours(6);
    public const int MaxEventos = 200;
    public const string DesdeInvalido = "desde debe ser una fecha ISO 8601 con zona, por ejemplo 2026-12-10T12:00:00-04:00.";
    public const string FechaInvalida = "desde y hasta deben ser fechas ISO 8601 con zona, por ejemplo 2026-12-10T12:00:00-04:00.";
    public const string DesdeDespuesDeHasta = "desde debe ser anterior a hasta.";
    public const string VentanaLarga = "La ventana puede ser de hasta 6 horas.";

    private static bool Leer(string? texto, out DateTimeOffset valor) =>
        DateTimeOffset.TryParse(texto, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out valor);

    /// <summary>The start of the events feed: <c>desde</c> or the last 6 h, never earlier than <c>ahora − 6 h</c>.</summary>
    public static (bool Ok, DateTimeOffset Desde) DesdeEventos(string? desde, DateTimeOffset ahora)
    {
        var minimo = ahora - Maxima;
        if (string.IsNullOrWhiteSpace(desde)) return (true, minimo);
        if (!Leer(desde, out var valor)) return (false, default);
        return (true, valor < minimo ? minimo : valor);
    }

    /// <summary><c>hasta</c> defaults to now and <c>desde</c> to <c>hasta − 6 h</c>; desde &lt; hasta and at most 6 h.</summary>
    public static ResultadoVentana LineaTiempo(string? desde, string? hasta, DateTimeOffset ahora)
    {
        var fin = ahora;
        if (!string.IsNullOrWhiteSpace(hasta) && !Leer(hasta, out fin)) return new ResultadoVentana(default, default, FechaInvalida);
        var inicio = fin - Maxima;
        if (!string.IsNullOrWhiteSpace(desde) && !Leer(desde, out inicio)) return new ResultadoVentana(default, default, FechaInvalida);
        if (inicio >= fin) return new ResultadoVentana(inicio, fin, DesdeDespuesDeHasta);
        if (fin - inicio > Maxima) return new ResultadoVentana(inicio, fin, VentanaLarga);
        return new ResultadoVentana(inicio, fin, null);
    }
}

/// <summary>Deletes the stored hub events older than <c>Sala__RetencionEventosHoras</c> (run by the hosted job every hour).</summary>
public sealed class RetencionEventosOperacion(IEventosOperacionRepository repositorio, SalaOptions options, TimeProvider time)
{
    public Task<int> PurgarAsync(CancellationToken cancellationToken) =>
        repositorio.BorrarAnterioresAsync(options.CorteRetencion(time.GetUtcNow()), cancellationToken);
}
