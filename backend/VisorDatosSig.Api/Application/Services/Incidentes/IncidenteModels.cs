using System.Globalization;

namespace VisorDatosSig.Api;

/// <summary>Incident categories (plan §3.1, D23); values of <c>dbo.TiposIncidente.Categoria</c>.</summary>
public static class CategoriasIncidente
{
    public const string AguaDrenaje = "AguaDrenaje";
    public const string TransitoVias = "TransitoVias";
    public const string ServiciosLimpieza = "ServiciosLimpieza";
    public const string Riesgo = "Riesgo";
    public static readonly IReadOnlyList<string> Todas = [AguaDrenaje, TransitoVias, ServiciosLimpieza, Riesgo];

    public static string Nombre(string categoria) => categoria switch
    {
        AguaDrenaje => "Agua y drenaje",
        TransitoVias => "Tránsito y vías",
        ServiciosLimpieza => "Servicios y limpieza",
        Riesgo => "Riesgo",
        _ => categoria
    };

    public static string? Normalizar(string? categoria) => Todas.FirstOrDefault(c => string.Equals(c, categoria?.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>Effect of an incident type on routing (D29, D39); values of <c>dbo.TiposIncidente.RestriccionRuteo</c>.</summary>
public static class RestriccionesRuteo
{
    public const string Ninguna = "Ninguna";
    public const string Bloqueo = "Bloqueo";
    public const string Penalizacion = "Penalizacion";
}

/// <summary>
/// Restriction a validator may choose when validating (S30 C1, <c>tipoRestriccion</c>). Without a choice the incident type
/// decides (<see cref="TipoIncidente.RestriccionRuteo"/>). A chosen Penalizacion uses the type's factor, else
/// <see cref="FactorPorDefecto"/> (×3, in thousandths like every factor of the API).
/// </summary>
public static class ReglaRestriccion
{
    public const uint FactorPorDefecto = 3000;

    /// <summary><c>Bloqueo</c> or <c>Penalizacion</c> (any case, trimmed); null for anything else.</summary>
    public static string? Normalizar(string? texto) =>
        string.Equals(texto?.Trim(), RestriccionesRuteo.Bloqueo, StringComparison.OrdinalIgnoreCase) ? RestriccionesRuteo.Bloqueo
        : string.Equals(texto?.Trim(), RestriccionesRuteo.Penalizacion, StringComparison.OrdinalIgnoreCase) ? RestriccionesRuteo.Penalizacion
        : null;

    /// <summary>The restriction the type suggests; null when the type does not affect routing.</summary>
    public static string? Sugerido(TipoIncidente tipo) =>
        tipo.RestriccionRuteo is RestriccionesRuteo.Bloqueo or RestriccionesRuteo.Penalizacion ? tipo.RestriccionRuteo : null;

    /// <summary>Penalty factor in thousandths: the type's configured factor, else 3000 (×3).</summary>
    public static uint Factor(TipoIncidente tipo) => tipo.FactorPenalizacion is { } f && f >= 1000 ? (uint)f : FactorPorDefecto;
}

/// <summary>Two pending reports that look like the same incident: <see cref="A"/> is the newer one, <see cref="B"/> the older one.</summary>
public sealed record ParDuplicado(Incidente A, Incidente B, double DistanciaM, double MinutosDiferencia);

/// <summary>
/// Duplicate rule shared by the fusion suggestion of the detail (with <c>Incidentes__FusionDistanciaMetros</c> and
/// <c>Incidentes__FusionVentanaMinutos</c>) and <c>GET /api/incidentes/duplicados</c> (S30 C3: 400 m and 60 min): two
/// pending reports of the same type, the second reported at most <c>ventana</c> before the first, at most
/// <c>distanciaMaxM</c> apart (great circle, rounded to 0.1 m).
/// </summary>
public static class ReglaDuplicados
{
    public const double DistanciaMaximaM = 400;
    public static readonly TimeSpan Ventana = TimeSpan.FromMinutes(60);

    /// <summary>True when <paramref name="previo"/> is a duplicate candidate of the newer report <paramref name="nuevo"/>.</summary>
    public static bool EsPar(Incidente nuevo, Incidente previo, double distanciaMaxM, TimeSpan ventana, out double distanciaM)
    {
        distanciaM = Math.Round(IncidenteService.DistanciaM(nuevo.Lat, nuevo.Lon, previo.Lat, previo.Lon), 1);
        return nuevo.IdIncidente != previo.IdIncidente
               && nuevo.Estado == EstadosIncidente.Pendiente && previo.Estado == EstadosIncidente.Pendiente
               && nuevo.IdTipo == previo.IdTipo
               && previo.FechaReporte <= nuevo.FechaReporte && previo.FechaReporte >= nuevo.FechaReporte - ventana
               && distanciaM <= distanciaMaxM;
    }

    /// <summary>Every pair among <paramref name="incidentes"/> (400 m, 60 min by default), newest report first, then closest.</summary>
    public static IReadOnlyList<ParDuplicado> Pares(IEnumerable<Incidente> incidentes, double distanciaMaxM = DistanciaMaximaM, TimeSpan? ventana = null)
    {
        var limite = ventana ?? Ventana;
        var ordenados = incidentes.Where(i => i.Estado == EstadosIncidente.Pendiente)
            .OrderByDescending(i => i.FechaReporte).ThenBy(i => i.IdIncidente).ToList();
        var pares = new List<ParDuplicado>();
        for (var i = 0; i < ordenados.Count; i++)
            for (var j = i + 1; j < ordenados.Count; j++)
                if (EsPar(ordenados[i], ordenados[j], distanciaMaxM, limite, out var distancia))
                    pares.Add(new ParDuplicado(ordenados[i], ordenados[j], distancia, Math.Round((ordenados[i].FechaReporte - ordenados[j].FechaReporte).TotalMinutes, 1)));
        return pares.OrderByDescending(p => p.A.FechaReporte).ThenBy(p => p.DistanciaM).ThenByDescending(p => p.B.FechaReporte).ToList();
    }
}

/// <summary>States of an incident (plan Etapa 5, §7.3); values of <c>dbo.Incidentes.Estado</c>.</summary>
public static class EstadosIncidente
{
    public const string Pendiente = "Pendiente";
    public const string Validado = "Validado";
    public const string Derivado = "Derivado";
    public const string Resuelto = "Resuelto";
    public const string Expirado = "Expirado";
    public const string Rechazado = "Rechazado";
    public const string Fusionado = "Fusionado";
    public static readonly IReadOnlyList<string> Todos = [Pendiente, Validado, Derivado, Resuelto, Expirado, Rechazado, Fusionado];

    /// <summary>The only states the public map shows (D25, principle 7).</summary>
    public static readonly IReadOnlyList<string> Publicos = [Validado, Derivado];

    public static string? Normalizar(string? estado) => Todos.FirstOrDefault(e => string.Equals(e, estado?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class OrigenesIncidente
{
    public const string Ciudadano = "Ciudadano";
    public const string Cuadrilla = "Cuadrilla";
    public const string Validador = "Validador";
}

/// <summary>Actions that move an incident through <see cref="MaquinaEstadosIncidente"/>.</summary>
public enum AccionIncidente
{
    Validar,
    Derivar,
    Rechazar,
    Fusionar,
    Resolver,
    Expirar,
    /// <summary>The incident receives a merged report as new evidence (renews a derived incident, D27).</summary>
    Evidencia
}

/// <summary>
/// Explicit state machine of an incident (plan Etapa 5):
/// Pendiente → Validado | Rechazado | Fusionado; Validado → Derivado | Resuelto | Expirado;
/// Derivado → Derivado (evidence) | Resuelto | Expirado. Resuelto, Expirado, Rechazado and Fusionado are final.
/// Any other combination is illegal (the API answers 409).
/// </summary>
public static class MaquinaEstadosIncidente
{
    private static readonly Dictionary<(string Estado, AccionIncidente Accion), string> Transiciones = new()
    {
        [(EstadosIncidente.Pendiente, AccionIncidente.Validar)] = EstadosIncidente.Validado,
        [(EstadosIncidente.Pendiente, AccionIncidente.Rechazar)] = EstadosIncidente.Rechazado,
        [(EstadosIncidente.Pendiente, AccionIncidente.Fusionar)] = EstadosIncidente.Fusionado,
        [(EstadosIncidente.Pendiente, AccionIncidente.Evidencia)] = EstadosIncidente.Pendiente,
        [(EstadosIncidente.Validado, AccionIncidente.Derivar)] = EstadosIncidente.Derivado,
        [(EstadosIncidente.Validado, AccionIncidente.Resolver)] = EstadosIncidente.Resuelto,
        [(EstadosIncidente.Validado, AccionIncidente.Expirar)] = EstadosIncidente.Expirado,
        [(EstadosIncidente.Validado, AccionIncidente.Evidencia)] = EstadosIncidente.Validado,
        [(EstadosIncidente.Derivado, AccionIncidente.Evidencia)] = EstadosIncidente.Derivado,
        [(EstadosIncidente.Derivado, AccionIncidente.Resolver)] = EstadosIncidente.Resuelto,
        [(EstadosIncidente.Derivado, AccionIncidente.Expirar)] = EstadosIncidente.Expirado,
    };

    /// <summary>The state after <paramref name="accion"/>, or null when the transition is illegal.</summary>
    public static string? Destino(string estado, AccionIncidente accion) => Transiciones.GetValueOrDefault((estado, accion));

    public static IReadOnlyCollection<(string Desde, AccionIncidente Accion, string Hacia)> Todas =>
        Transiciones.Select(t => (t.Key.Estado, t.Key.Accion, t.Value)).ToArray();

    public static string Verbo(AccionIncidente accion) => accion switch
    {
        AccionIncidente.Validar => "validar",
        AccionIncidente.Derivar => "derivar",
        AccionIncidente.Rechazar => "rechazar",
        AccionIncidente.Fusionar => "fusionar",
        AccionIncidente.Resolver => "resolver",
        AccionIncidente.Expirar => "dar por vencido",
        _ => "sumar evidencia a"
    };
}

/// <summary>
/// A row of <c>dbo.TiposIncidente</c>. <see cref="FactorPenalizacion"/> is in thousandths (≥ 1000) and, like
/// <see cref="RadioPenalizacionM"/>, only applies to Penalizacion types; both stay NULL until an administrator sets them
/// (no figure is invented). <see cref="VigenciaHastaResolver"/>: the validator may choose "hasta resolver" (no end).
/// </summary>
public sealed record TipoIncidente(
    int IdTipo,
    string Codigo,
    string Categoria,
    string Nombre,
    string RestriccionRuteo,
    int? FactorPenalizacion,
    int? RadioPenalizacionM,
    int VigenciaPorDefectoHoras,
    bool VigenciaHastaResolver,
    int? IdEntidadSugerida,
    bool MuestraAvisoSeguridad,
    int? Prioridad = null,
    bool GeneraOrdenCuadrilla = false);

/// <summary>Catalog of §3.1 (D23, D29, D31, D39, D41): the 15 types seeded by <c>14_Incidentes.sql</c>.</summary>
public static class CatalogoIncidentes
{
    /// <summary>Safety notice of the Riesgo category (§3.1, proposed copy). Emergency numbers are pending verification (P13).</summary>
    public const string AvisoSeguridad = "Si hay peligro inmediato, alejate y llamá a emergencias. Después reportá acá.";

    public static readonly IReadOnlyList<TipoIncidente> Tipos =
    [
        new(1, "CalleAnegada", CategoriasIncidente.AguaDrenaje, "Calle anegada", RestriccionesRuteo.Bloqueo, null, null, 6, false, null, false),
        new(2, "SumideroTapado", CategoriasIncidente.AguaDrenaje, "Sumidero tapado", RestriccionesRuteo.Penalizacion, null, null, 168, false, null, false),
        new(3, "CanalDesbordado", CategoriasIncidente.AguaDrenaje, "Canal desbordado", RestriccionesRuteo.Penalizacion, null, null, 12, false, null, false),
        new(4, "FugaAgua", CategoriasIncidente.AguaDrenaje, "Fuga de agua", RestriccionesRuteo.Ninguna, null, null, 72, false, null, false),
        new(5, "CalleBloqueada", CategoriasIncidente.TransitoVias, "Calle bloqueada", RestriccionesRuteo.Bloqueo, null, null, 24, true, null, false),
        new(6, "Bache", CategoriasIncidente.TransitoVias, "Bache", RestriccionesRuteo.Ninguna, null, null, 720, false, null, false),
        new(7, "SemaforoApagado", CategoriasIncidente.TransitoVias, "Semáforo apagado", RestriccionesRuteo.Ninguna, null, null, 24, false, null, false),
        new(8, "ObraSinSenalizar", CategoriasIncidente.TransitoVias, "Obra sin señalizar", RestriccionesRuteo.Ninguna, null, null, 168, false, null, false),
        new(9, "BasuraAcumulada", CategoriasIncidente.ServiciosLimpieza, "Basura acumulada", RestriccionesRuteo.Ninguna, null, null, 168, false, null, false),
        new(10, "Microbasural", CategoriasIncidente.ServiciosLimpieza, "Microbasural", RestriccionesRuteo.Ninguna, null, null, 720, false, null, false),
        new(11, "AlumbradoApagado", CategoriasIncidente.ServiciosLimpieza, "Alumbrado apagado", RestriccionesRuteo.Ninguna, null, null, 336, false, null, false),
        new(12, "ArbolCaido", CategoriasIncidente.ServiciosLimpieza, "Árbol caído", RestriccionesRuteo.Bloqueo, null, null, 24, true, null, false),
        new(13, "CableCaido", CategoriasIncidente.Riesgo, "Cable caído", RestriccionesRuteo.Bloqueo, null, null, 24, true, null, true),
        new(14, "IncendioPastizalBasura", CategoriasIncidente.Riesgo, "Incendio de pastizal o basura", RestriccionesRuteo.Ninguna, null, null, 6, false, null, true),
        new(15, "PosteEnRiesgo", CategoriasIncidente.Riesgo, "Poste en riesgo", RestriccionesRuteo.Ninguna, null, null, 168, false, null, true),
    ];
}

/// <summary>A row of <c>dbo.EntidadesResponsables</c> (D27, D28). <see cref="Verificado"/> is false until confirmed with an official source (P12).</summary>
public sealed record EntidadResponsable(
    int IdEntidad,
    string Nombre,
    string? CanalOficialUrl,
    string? CanalOficialTexto,
    bool Verificado,
    string? FuenteVerificacion,
    bool Activa);

/// <summary>Values written by <c>POST/PUT /api/admin/entidades</c>.</summary>
public sealed record DatosEntidad(string Nombre, string? CanalOficialUrl, string? CanalOficialTexto, bool Verificado, string? FuenteVerificacion, bool Activa);

/// <summary>
/// Null preserves the routing defaults and the crew-order switch. For priority, <c>CambiarPrioridad</c> distinguishes
/// preserve from clear.
/// </summary>
public sealed record CambioTipoIncidente(int? FactorPenalizacion, int? RadioPenalizacionM, int? VigenciaPorDefectoHoras,
    bool CambiarPrioridad = false, int? Prioridad = null, bool? GeneraOrdenCuadrilla = null);

public sealed record ActualizacionTipoIncidente(TipoIncidente Tipo, bool Modificado);

/// <summary>A row of <c>dbo.Incidentes</c> (§7.3). <see cref="Lat"/>/<see cref="Lon"/> are the POINT of <c>Geom</c> (SRID 4326).</summary>
public sealed record Incidente(
    Guid IdIncidente,
    string CodigoSeguimiento,
    int IdTipo,
    string Estado,
    double Lat,
    double Lon,
    long? CeldaH3,
    string? Descripcion,
    string? FotoClave,
    DateTimeOffset? FotoEliminadaEn,
    string Origen,
    Guid? IdCuentaReportante,
    DateTimeOffset? CuentaDesvinculadaEn,
    DateTimeOffset FechaReporte,
    Guid? IdValidador = null,
    DateTimeOffset? FechaValidacion = null,
    DateTimeOffset? VigenteHasta = null,
    int? IdEntidadDerivada = null,
    DateTimeOffset? FechaDerivacion = null,
    DateTimeOffset? UltimaEvidenciaEn = null,
    Guid? IdIncidenteFusion = null,
    DateTimeOffset? FechaCierre = null)
{
    public bool TieneFoto => FotoClave is not null && FotoEliminadaEn is null;
}

/// <summary>WGS 84 bounding box <c>minLon,minLat,maxLon,maxLat</c>.</summary>
public sealed record Bbox(double MinLon, double MinLat, double MaxLon, double MaxLat)
{
    public bool Contiene(double lat, double lon) => lon >= MinLon && lon <= MaxLon && lat >= MinLat && lat <= MaxLat;

    /// <summary>Parses <c>minLon,minLat,maxLon,maxLat</c>; null when the text is not a valid box.</summary>
    public static Bbox? Parse(string? text)
    {
        var parts = (text ?? "").Split(',');
        if (parts.Length != 4) return null;
        var values = new double[4];
        for (var i = 0; i < 4; i++)
            if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) || !double.IsFinite(values[i])) return null;
        var box = new Bbox(values[0], values[1], values[2], values[3]);
        return box.MinLon is >= -180 and <= 180 && box.MaxLon is >= -180 and <= 180 && box.MinLat is >= -90 and <= 90 && box.MaxLat is >= -90 and <= 90 &&
               box.MinLon < box.MaxLon && box.MinLat < box.MaxLat
            ? box
            : null;
    }
}

/// <summary>Filters of the team inbox. Empty <see cref="Estados"/> or <see cref="IdTipos"/> means "any".</summary>
public sealed record FiltroIncidentes(IReadOnlyCollection<string> Estados, IReadOnlyCollection<int> IdTipos, Bbox? Bbox, int Page, int PageSize, bool OrdenarPorPrioridad = false);

public sealed record PaginaIncidentes(IReadOnlyList<Incidente> Items, int Total, int Page, int PageSize);

/// <summary>The <c>Idempotency-Key</c> of a report and the SHA-256 (hex) of its payload.</summary>
public sealed record ClaveIdempotencia(string Clave, string Hash);

/// <summary>A row of <c>dbo.IncidentesIdempotencia</c> (script 16): the incident a key of an account created.</summary>
public sealed record RegistroIdempotencia(Guid IdCuenta, string Clave, string Hash, Guid IdIncidente, DateTimeOffset FechaRegistro);

/// <summary>Storage of incidents, types and responsible entities (<c>14_Incidentes.sql</c>) and report keys (<c>16_Idempotencia_Incidentes.sql</c>).</summary>
public interface IIncidenteRepository
{
    Task<IReadOnlyList<TipoIncidente>> ListarTiposAsync(CancellationToken cancellationToken);

    /// <summary>Applies the requested changes; null when the type does not exist.</summary>
    Task<ActualizacionTipoIncidente?> ActualizarTipoAsync(int idTipo, CambioTipoIncidente cambio, DateTimeOffset ahora, CancellationToken cancellationToken);

    Task<IReadOnlyList<EntidadResponsable>> ListarEntidadesAsync(CancellationToken cancellationToken);
    Task<EntidadResponsable> CrearEntidadAsync(DatosEntidad datos, DateTimeOffset ahora, CancellationToken cancellationToken);

    /// <summary>Null when the entity does not exist.</summary>
    Task<EntidadResponsable?> ActualizarEntidadAsync(int idEntidad, DatosEntidad datos, DateTimeOffset ahora, CancellationToken cancellationToken);

    Task InsertarAsync(Incidente incidente, CancellationToken cancellationToken);
    Task<Incidente?> ObtenerAsync(Guid idIncidente, CancellationToken cancellationToken);

    /// <summary>Team inbox, newest first unless ordered by type priority and then oldest first.</summary>
    Task<PaginaIncidentes> ListarAsync(FiltroIncidentes filtro, CancellationToken cancellationToken);

    /// <summary>Reports of an account, newest first.</summary>
    Task<IReadOnlyList<Incidente>> ListarDeCuentaAsync(Guid idCuenta, CancellationToken cancellationToken);

    /// <summary>Validado or Derivado incidents still in force at <paramref name="ahora"/> (VigenteHasta NULL or later), newest first.</summary>
    Task<IReadOnlyList<Incidente>> ListarPublicosAsync(Bbox? bbox, IReadOnlyCollection<int> idTipos, DateTimeOffset ahora, int maximo, CancellationToken cancellationToken);

    /// <summary>Pending incidents of the type reported at or after <paramref name="desde"/>.</summary>
    Task<IReadOnlyList<Incidente>> ListarPendientesAsync(int idTipo, DateTimeOffset desde, CancellationToken cancellationToken);

    /// <summary>Validado or Derivado incidents whose VigenteHasta is at or before <paramref name="ahora"/>.</summary>
    Task<IReadOnlyList<Incidente>> ListarVencidosAsync(DateTimeOffset ahora, CancellationToken cancellationToken);

    /// <summary>
    /// Writes every mutable column of <paramref name="incidente"/> only if the stored state is still
    /// <paramref name="estadoEsperado"/>; false when it changed meanwhile or the incident does not exist.
    /// </summary>
    Task<bool> ActualizarAsync(Incidente incidente, string estadoEsperado, CancellationToken cancellationToken);

    /// <summary>
    /// Account deletion (D19, V21): <c>IdCuentaReportante = NULL</c>, <c>CuentaDesvinculadaEn</c> set; the incidents stay.
    /// The account's idempotency keys are deleted.
    /// </summary>
    Task DesvincularCuentaAsync(Guid idCuenta, DateTimeOffset ahora, CancellationToken cancellationToken);

    /// <summary>The key of the account registered at or after <paramref name="desde"/>; null when there is none (or it is older).</summary>
    Task<RegistroIdempotencia?> BuscarIdempotenciaAsync(Guid idCuenta, string clave, DateTimeOffset desde, CancellationToken cancellationToken);

    /// <summary>
    /// Atomically inserts the incident and its key, unless the account already has that key registered at or after
    /// <paramref name="desde"/>: then nothing is inserted and the existing key is returned. An older row of the same key
    /// is replaced. Two simultaneous calls with the same key insert one incident.
    /// </summary>
    Task<RegistroIdempotencia?> InsertarConIdempotenciaAsync(Incidente incidente, RegistroIdempotencia registro, DateTimeOffset desde, CancellationToken cancellationToken);

    /// <summary>Deletes the keys registered before <paramref name="desde"/>; returns how many.</summary>
    Task<int> BorrarIdempotenciaVencidaAsync(DateTimeOffset desde, CancellationToken cancellationToken);
}

/// <summary>
/// Configuration of incidents (plan Etapa 5). Environment names: <c>Incidentes__FotosPath</c> (private photo folder,
/// default <c>{ContentRoot}/uploads/incidentes</c>), <c>Incidentes__IntervaloExpiracionSegundos</c> (60),
/// <c>Incidentes__FusionDistanciaMetros</c> (100), <c>Incidentes__FusionVentanaMinutos</c> (180),
/// <c>Incidentes__MaxPublicos</c> (1000), <c>Incidentes__MaxAjusteMetros</c> (50; snap of a Bloqueo to its segment),
/// <c>RateLimits__Incidentes__PermitLimit</c> (5), <c>RateLimits__Incidentes__WindowSeconds</c> (300) and
/// <c>Incidentes__IdempotenciaDias</c> (7; 7 to 365: how long an <c>Idempotency-Key</c> of a report is remembered).
/// </summary>
public sealed class IncidenteOptions
{
    public const byte CeldaH3Resolucion = 9;
    public const long MaxFotoBytes = FieldExecutionEndpoints.MaxPhotoBytes;
    public const int MaxDescripcion = 500;

    public string? FotosPath { get; init; }
    public TimeSpan IntervaloExpiracion { get; init; } = TimeSpan.FromSeconds(60);
    public double FusionDistanciaMetros { get; init; } = 100;
    public TimeSpan FusionVentana { get; init; } = TimeSpan.FromMinutes(180);
    public int MaxPublicos { get; init; } = 1000;
    public double MaxAjusteMetros { get; init; } = 50;
    public int ReportesPermitidos { get; init; } = 5;
    public TimeSpan VentanaReportes { get; init; } = TimeSpan.FromSeconds(300);
    /// <summary>Days an <c>Idempotency-Key</c> is remembered; never fewer than 7.</summary>
    public int IdempotenciaDias { get; init; } = 7;

    public static IncidenteOptions From(IConfiguration configuration) => new()
    {
        FotosPath = string.IsNullOrWhiteSpace(configuration["Incidentes:FotosPath"]) ? null : configuration["Incidentes:FotosPath"]!.Trim(),
        IntervaloExpiracion = TimeSpan.FromSeconds(Read(configuration, "Incidentes:IntervaloExpiracionSegundos", 60)),
        FusionDistanciaMetros = Read(configuration, "Incidentes:FusionDistanciaMetros", 100),
        FusionVentana = TimeSpan.FromMinutes(Read(configuration, "Incidentes:FusionVentanaMinutos", 180)),
        MaxPublicos = (int)Read(configuration, "Incidentes:MaxPublicos", 1000),
        MaxAjusteMetros = Read(configuration, "Incidentes:MaxAjusteMetros", 50),
        ReportesPermitidos = (int)Read(configuration, "RateLimits:Incidentes:PermitLimit", 5),
        VentanaReportes = TimeSpan.FromSeconds(Read(configuration, "RateLimits:Incidentes:WindowSeconds", 300)),
        IdempotenciaDias = (int)Math.Clamp(Math.Floor(Read(configuration, "Incidentes:IdempotenciaDias", 7)), 7, 365)
    };

    private static double Read(IConfiguration configuration, string key, double fallback) =>
        double.TryParse(configuration[key], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : fallback;
}

/// <summary>Real-time events of <c>/hubs/operacion</c> (plan Etapa 5).</summary>
public interface IOperacionEventos
{
    /// <summary>Sends <paramref name="evento"/> to the connections of the given roles. Never throws.</summary>
    Task PublicarAsync(string evento, object payload, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default);

    /// <summary>Sends <paramref name="evento"/> only to the connections of one account that hold one of the given roles (crew events, Etapa 7). Never throws.</summary>
    Task PublicarACuentaAsync(string evento, object payload, Guid idCuenta, IReadOnlyCollection<string> roles, CancellationToken cancellationToken = default);
}

public static class EventosOperacion
{
    public const string IncidenteReportado = "IncidenteReportado";
    public const string IncidenteEstadoCambiado = "IncidenteEstadoCambiado";
    public const string IncidenteValidado = "IncidenteValidado";
    public const string RestriccionActivada = "RestriccionActivada";
    public const string RestriccionLevantada = "RestriccionLevantada";
    /// <summary>To the crew account that received an order (new or reassigned).</summary>
    public const string OrdenCuadrillaAsignada = "OrdenCuadrillaAsignada";
    /// <summary>To the crew account that lost an order (cancelled or reassigned).</summary>
    public const string OrdenCuadrillaRetirada = "OrdenCuadrillaRetirada";
    /// <summary>To validators and administrators: an order was created, cancelled or reassigned.</summary>
    public const string OrdenCuadrillaActualizada = "OrdenCuadrillaActualizada";
    /// <summary>To validators and administrators: a crew stored an execution (any result).</summary>
    public const string EjecucionCuadrillaRegistrada = "EjecucionCuadrillaRegistrada";

    /// <summary>Who reviews pending reports: Validador and Administrador (never Ciudadano, D25).</summary>
    public static readonly IReadOnlyList<string> Revisores = [RolesAlerta.Validador, RolesAlerta.Administrador];

    /// <summary>Crew accounts only (per-account events).</summary>
    public static readonly IReadOnlyList<string> Cuadrillas = [RolesAlerta.Cuadrilla];

    /// <summary>The whole team: Validador, Cuadrilla and Administrador.</summary>
    public static readonly IReadOnlyList<string> Equipo = [RolesAlerta.Validador, RolesAlerta.Cuadrilla, RolesAlerta.Administrador];
}
