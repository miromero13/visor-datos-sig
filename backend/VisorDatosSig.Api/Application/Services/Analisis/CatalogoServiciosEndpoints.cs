using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlertaCore;

namespace VisorDatosSig.Api;

public sealed record TipoServicioRequest(
    string? Codigo,
    string? Nombre,
    string? Descripcion,
    string? Icono,
    string? ColorHex,
    bool? EnAccesibilidad,
    string? TagOsmQuery,
    int? Orden,
    bool? Activo);

public sealed record ServicioRequest(
    string? Tipo,
    string? Nombre,
    double? Lat,
    double? Lon,
    string? Direccion,
    string? ReferenciaZona,
    string? Telefono,
    string? Horario,
    string? EstadoOperativo,
    string? Notas,
    JsonElement? Metadatos,
    bool? VerificadoManual,
    string? Fuente);

public sealed record CambiarActivoRequest(bool Activo);

public sealed record BboxRequest(double Sur, double Oeste, double Norte, double Este);

public sealed record ExpandirHexagonosRequest(
    string? Modo,
    string? Preset,
    BboxRequest? Bbox,
    double? Lat,
    double? Lon,
    int? AnillosK,
    string[]? Celdas,
    string? Fuente);

public sealed record QuitarExpansionRequest(string[]? Celdas, BboxRequest? Bbox);

public sealed record PresetCobertura(string Codigo, string Nombre, string Descripcion, double Sur, double Oeste, double Norte, double Este);

/// <summary>
/// Extensible service catalog CRUD, multi-category public map endpoints, and interactive H3 hexagon expansion
/// for Santa Cruz de la Sierra (2026–2027).
/// </summary>
public static class CatalogoServiciosEndpoints
{
    public const int MaxHexagonosPorDefecto = 25_000;
    private const int MaxFeaturesCobertura = 12_000;
    private static readonly Regex CodigoValido = new(@"^[A-Za-z][A-Za-z0-9_]{1,31}$", RegexOptions.Compiled);
    private static readonly Regex ColorValido = new(@"^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

    public static readonly IReadOnlyList<PresetCobertura> PresetsCobertura =
    [
        new("santa-cruz", "Santa Cruz central", "Área urbana central (~15×15 km).", -17.86, -63.24, -17.72, -63.10),
        new("gran-santa-cruz", "Gran Santa Cruz 2026–2027", "Anillos exteriores, Plan 3000, Villa 1.º de Mayo, Pampa de la Isla, Virgen de Luján, Cotoca, Warnes, La Guardia norte, Paurito y Urubó/Porongo.", -17.98, -63.36, -17.50, -63.00),
    ];

    private static IResult Problem(int status, string detail) =>
        Results.Problem(statusCode: status, title: status switch
        {
            400 => "Bad Request",
            404 => "Not Found",
            503 => "Service Unavailable",
            _ => ((HttpStatusCode)status).ToString()
        }, detail: detail);

    private static async Task<IResult> Seguro(ILogger logger, string operacion, Func<Task<IResult>> handler)
    {
        try
        {
            return await handler();
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not BadHttpRequestException and not JsonException)
        {
            logger.LogError(exception, "CatalogoServicios: falló {Operacion}.", operacion);
            return Problem(503, "El servicio no está disponible en este momento. Volvé a intentar en unos minutos.");
        }
    }

    private static string? ActorDe(ClaimsPrincipal principal) =>
        "cuenta:" + JwtTokenService.CuentaIdFromPrincipal(principal);

    private static bool CoordenadaEnBolivia(double lat, double lon) =>
        double.IsFinite(lat) && double.IsFinite(lon)
        && lat is >= -23.0 and <= -9.0
        && lon is >= -70.0 and <= -57.0;

    private static bool LeerCaja(string? bbox, out Bbox? caja)
    {
        caja = null;
        if (string.IsNullOrWhiteSpace(bbox)) return true;
        caja = Bbox.Parse(bbox);
        return caja is not null;
    }

    private static JsonElement? ParsearMetadatos(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static object ServicioDto(ServicioEmergencia s) => new
    {
        id = s.IdServicio.ToString(CultureInfo.InvariantCulture),
        idNumero = s.IdServicio,
        tipo = s.Tipo,
        nombre = s.Nombre,
        lat = s.Lat,
        lon = s.Lon,
        direccion = s.Direccion,
        referenciaZona = s.ReferenciaZona,
        telefono = s.Telefono,
        horario = s.Horario,
        estadoOperativo = s.EstadoOperativo,
        origen = s.Origen,
        verificadoManual = s.VerificadoManual,
        notas = s.Notas,
        metadatos = ParsearMetadatos(s.MetadatosJson),
        activo = s.Activo,
        fuente = s.Fuente,
        fecha = s.FechaFuente,
        actualizadoEn = s.ActualizadoEn,
        osm = s.OsmTipo is not null && s.OsmId is not null
            ? s.OsmTipo + s.OsmId.Value.ToString(CultureInfo.InvariantCulture)
            : null
    };

    private static object TipoDto(TipoServicioCatalogo t, int? cantidad = null) => new
    {
        codigo = t.Codigo,
        nombre = t.Nombre,
        descripcion = t.Descripcion,
        icono = t.Icono,
        colorHex = t.ColorHex,
        enAccesibilidad = t.EnAccesibilidad,
        tagOsmQuery = t.TagOsmQuery,
        orden = t.Orden,
        activo = t.Activo,
        esSistema = t.EsSistema,
        cantidad
    };

    public static IEndpointRouteBuilder MapCatalogoServiciosYHexagonos(this IEndpointRouteBuilder app)
    {
        app.MapCatalogoExterno();

        // ---- Público ----

        app.MapGet("/api/public/tipos-servicio", (DatosAnalisis datos, ILogger<AccesibilidadService> logger, CancellationToken ct) =>
            Seguro(logger, "el catálogo público de tipos de servicio", async () =>
            {
                var tipos = await datos.TiposServicioAsync(ct);
                var servicios = await datos.ServiciosCatalogoAsync(ct);
                var conteos = servicios
                    .GroupBy(s => s.Tipo, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

                return Results.Ok(new
                {
                    data = new
                    {
                        items = tipos.Select(t => TipoDto(t, conteos.GetValueOrDefault(t.Codigo, 0)))
                    },
                    meta = new { }
                });
            }))
            .RequireRateLimiting(AccountRateLimits.PublicoPorIp);

        app.MapGet("/api/public/servicios", (
            string? tipos,
            string? bbox,
            string? q,
            bool? soloOperativos,
            DatosAnalisis datos,
            ILogger<AccesibilidadService> logger,
            CancellationToken ct) =>
            Seguro(logger, "la lista pública de servicios", async () =>
            {
                if (!LeerCaja(bbox, out var caja)) return Problem(400, "bbox debe ser minLon,minLat,maxLon,maxLat en grados (WGS 84).");
                var catalogo = await datos.TiposServicioAsync(ct);
                var todos = await datos.ServiciosCatalogoAsync(ct);

                HashSet<string>? filtroTipos = null;
                if (!string.IsNullOrWhiteSpace(tipos))
                {
                    filtroTipos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var parte in tipos.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var norm = TiposServicio.NormalizarEnCatalogo(parte, catalogo);
                        if (norm is not null) filtroTipos.Add(norm);
                    }
                }

                IEnumerable<ServicioEmergencia> filtrados = todos;
                if (filtroTipos is not null) filtrados = filtrados.Where(s => filtroTipos.Contains(s.Tipo));
                if (caja is not null) filtrados = filtrados.Where(s => caja.Contiene(s.Lat, s.Lon));
                if (soloOperativos == true)
                    filtrados = filtrados.Where(s => string.Equals(s.EstadoOperativo, EstadosOperativosServicio.Operativo, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrWhiteSpace(q))
                {
                    var term = q.Trim();
                    filtrados = filtrados.Where(s =>
                        (s.Nombre?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                        || (s.Direccion?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                        || (s.ReferenciaZona?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
                }

                var lista = filtrados.ToList();
                var fuentes = lista.Select(s => s.Fuente).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct().ToList();
                return Results.Ok(new
                {
                    data = new
                    {
                        items = lista.Select(ServicioDto),
                        fuente = fuentes.Count == 0 ? null : string.Join("; ", fuentes),
                        fecha = lista.Count == 0 ? null : lista.Max(s => s.FechaFuente),
                        nota = lista.Count == 0
                            ? "Todavía no hay servicios cargados para este filtro: podés importarlos desde OpenStreetMap (panel de administración o `alerta-build servicios --load-db`) o registrarlos manualmente. No se muestran ubicaciones inventadas."
                            : null
                    },
                    meta = new { total = lista.Count }
                });
            }))
            .RequireRateLimiting(AccountRateLimits.PublicoPorIp);

        // ---- Administración de categorías (Solo Administrador) ----

        app.MapGet("/api/admin/tipos-servicio", (ITiposServicioRepository repo, IServiciosRepository serviciosRepo, ILogger<AccesibilidadService> logger, CancellationToken ct) =>
            Seguro(logger, "la lista admin de tipos de servicio", async () =>
            {
                var tipos = await repo.ListarAsync(soloActivos: false, ct);
                var servicios = await serviciosRepo.ListarAdminAsync(incluirInactivos: true, ct);
                var conteos = servicios
                    .Where(s => s.Activo)
                    .GroupBy(s => s.Tipo, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
                return Results.Ok(new
                {
                    data = new { items = tipos.Select(t => TipoDto(t, conteos.GetValueOrDefault(t.Codigo, 0))) },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        app.MapPost("/api/admin/tipos-servicio", (
            TipoServicioRequest? body,
            ClaimsPrincipal principal,
            ITiposServicioRepository repo,
            DatosAnalisis datos,
            AuthAuditService audit,
            ILogger<AccesibilidadService> logger,
            CancellationToken ct) =>
            Seguro(logger, "el alta de tipo de servicio", async () =>
            {
                var (error, modelo) = ValidarTipo(body, codigoUrl: null);
                if (error is not null) return Problem(400, error);
                var existente = await repo.ObtenerAsync(modelo!.Codigo, ct);
                if (existente is not null) return Problem(409, $"Ya existe una categoría con el código «{modelo.Codigo}».");

                var guardado = await repo.GuardarAsync(modelo, ct);
                datos.InvalidateTipos();
                audit.Record("AlertaTipoServicioCreado", login: ActorDe(principal), reason: $"codigo:{guardado.Codigo};acc:{guardado.EnAccesibilidad}");
                return Results.Created($"/api/admin/tipos-servicio/{guardado.Codigo}", new { data = TipoDto(guardado, 0), meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy)
            .RequireRateLimiting(AccountRateLimits.PorCuenta);

        app.MapPut("/api/admin/tipos-servicio/{codigo}", (
            string codigo,
            TipoServicioRequest? body,
            ClaimsPrincipal principal,
            ITiposServicioRepository repo,
            DatosAnalisis datos,
            AuthAuditService audit,
            ILogger<AccesibilidadService> logger,
            CancellationToken ct) =>
            Seguro(logger, "la edición de tipo de servicio", async () =>
            {
                var existente = await repo.ObtenerAsync(codigo, ct);
                if (existente is null) return Problem(404, $"La categoría «{codigo}» no existe.");
                var (error, modelo) = ValidarTipo(body, codigoUrl: existente.Codigo, esSistema: existente.EsSistema);
                if (error is not null) return Problem(400, error);

                var guardado = await repo.GuardarAsync(modelo!, ct);
                datos.InvalidateTipos();
                audit.Record("AlertaTipoServicioActualizado", login: ActorDe(principal), reason: $"codigo:{guardado.Codigo};activo:{guardado.Activo};acc:{guardado.EnAccesibilidad}");
                return Results.Ok(new { data = TipoDto(guardado), meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy)
            .RequireRateLimiting(AccountRateLimits.PorCuenta);

        // ---- Gestión manual de servicios (Validador o Administrador; baja/reactivación solo Admin) ----

        app.MapGet("/api/admin/servicios", (
            string? tipo,
            string? estado,
            string? origen,
            string? q,
            bool? incluirInactivos,
            IServiciosRepository repo,
            ILogger<AccesibilidadService> logger,
            CancellationToken ct) =>
            Seguro(logger, "la lista operativa de servicios", async () =>
            {
                var todos = await repo.ListarAdminAsync(incluirInactivos ?? true, ct);
                IEnumerable<ServicioEmergencia> filtrados = todos;
                if (!string.IsNullOrWhiteSpace(tipo))
                    filtrados = filtrados.Where(s => string.Equals(s.Tipo, tipo.Trim(), StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrWhiteSpace(estado))
                    filtrados = filtrados.Where(s => string.Equals(s.EstadoOperativo, estado.Trim(), StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrWhiteSpace(origen))
                    filtrados = filtrados.Where(s => string.Equals(s.Origen, origen.Trim(), StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrWhiteSpace(q))
                {
                    var term = q.Trim();
                    filtrados = filtrados.Where(s =>
                        (s.Nombre?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                        || (s.Direccion?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                        || (s.ReferenciaZona?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
                        || (s.Notas?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
                }
                var lista = filtrados.ToList();
                return Results.Ok(new
                {
                    data = new
                    {
                        items = lista.Select(ServicioDto),
                        resumen = new
                        {
                            total = lista.Count,
                            activos = lista.Count(s => s.Activo),
                            verificadosManuales = lista.Count(s => s.VerificadoManual),
                            conDireccion = lista.Count(s => !string.IsNullOrWhiteSpace(s.Direccion))
                        }
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapPost("/api/admin/servicios", (
            ServicioRequest? body,
            ClaimsPrincipal principal,
            ITiposServicioRepository tiposRepo,
            IServiciosRepository repo,
            DatosAnalisis datos,
            AuthAuditService audit,
            TimeProvider time,
            ILogger<AccesibilidadService> logger,
            CancellationToken ct) =>
            Seguro(logger, "el alta manual de un servicio", async () =>
            {
                var tipos = await tiposRepo.ListarAsync(soloActivos: true, ct);
                var (error, modelo) = ValidarServicio(body, tipos);
                if (error is not null) return Problem(400, error);

                var actor = ActorDe(principal);
                var creado = await repo.CrearAsync(modelo!, actor, time.GetUtcNow(), ct);
                datos.InvalidateServicios();
                audit.Record("AlertaServicioCreado", login: actor, reason: $"id:{creado.IdServicio};tipo:{creado.Tipo}");
                return Results.Created($"/api/admin/servicios/{creado.IdServicio}", new { data = ServicioDto(creado), meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy)
            .RequireRateLimiting(AccountRateLimits.PorCuenta);

        app.MapPut("/api/admin/servicios/{id:int}", (
            int id,
            ServicioRequest? body,
            ClaimsPrincipal principal,
            ITiposServicioRepository tiposRepo,
            IServiciosRepository repo,
            DatosAnalisis datos,
            AuthAuditService audit,
            TimeProvider time,
            ILogger<AccesibilidadService> logger,
            CancellationToken ct) =>
            Seguro(logger, "la actualización de un servicio", async () =>
            {
                var tipos = await tiposRepo.ListarAsync(soloActivos: false, ct);
                var (error, modelo) = ValidarServicio(body, tipos);
                if (error is not null) return Problem(400, error);

                var actor = ActorDe(principal);
                var actualizado = await repo.ActualizarAsync(id, modelo!, actor, time.GetUtcNow(), ct);
                if (actualizado is null) return Problem(404, "El servicio indicado no existe.");
                datos.InvalidateServicios();
                audit.Record("AlertaServicioActualizado", login: actor, reason: $"id:{id};tipo:{actualizado.Tipo};verificado:{actualizado.VerificadoManual}");
                return Results.Ok(new { data = ServicioDto(actualizado), meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy)
            .RequireRateLimiting(AccountRateLimits.PorCuenta);

        app.MapPatch("/api/admin/servicios/{id:int}/activo", (
            int id,
            CambiarActivoRequest? body,
            ClaimsPrincipal principal,
            IServiciosRepository repo,
            DatosAnalisis datos,
            AuthAuditService audit,
            TimeProvider time,
            ILogger<AccesibilidadService> logger,
            CancellationToken ct) =>
            Seguro(logger, "el cambio de estado de un servicio", async () =>
            {
                if (body is null) return Problem(400, "Indicá si el servicio queda activo o inactivo.");
                var actor = ActorDe(principal);
                var actualizado = await repo.CambiarActivoAsync(id, body.Activo, actor, time.GetUtcNow(), ct);
                if (actualizado is null) return Problem(404, "El servicio indicado no existe.");
                datos.InvalidateServicios();
                audit.Record("AlertaServicioEstado", login: actor, reason: $"id:{id};activo:{body.Activo}");
                return Results.Ok(new { data = ServicioDto(actualizado), meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy)
            .RequireRateLimiting(AccountRateLimits.PorCuenta);

        // ---- Cobertura y expansión interactiva de hexágonos H3 ----

        app.MapGet("/api/analisis/hexagonos/cobertura", (
            string? bbox,
            bool? incluirGeometria,
            AccesibilidadService accesibilidad,
            DatosAnalisis datos,
            GrafoVigenteService grafos,
            ILogger<AccesibilidadService> logger,
            CancellationToken ct) =>
            Seguro(logger, "la cobertura de hexágonos H3", async () =>
            {
                if (!LeerCaja(bbox, out var caja)) return Problem(400, "bbox debe ser minLon,minLat,maxLon,maxLat en grados (WGS 84).");
                var poblacion = await datos.PoblacionAsync(ct);
                var celdasRed = grafos.Estado is { } estado
                    ? accesibilidad.CeldasDeRed(estado.Grafo).Select(c => unchecked((long)c)).ToHashSet()
                    : new HashSet<long>();

                var todas = new HashSet<long>(poblacion.Keys);
                foreach (var c in celdasRed) todas.Add(c);

                var conRed = todas.Count(c => celdasRed.Contains(c));
                var expansionManual = poblacion.Values.Count(p => string.Equals(p.Origen, "ExpansionPanel", StringComparison.OrdinalIgnoreCase));

                object? geojson = null;
                var truncado = false;
                if (incluirGeometria != false)
                {
                    var features = new List<object>();
                    foreach (var idHex in todas.OrderBy(x => x))
                    {
                        if (!GeometriaHex.EnCaja(idHex, caja)) continue;
                        if (features.Count >= MaxFeaturesCobertura)
                        {
                            truncado = true;
                            break;
                        }
                        var tieneRed = celdasRed.Contains(idHex);
                        poblacion.TryGetValue(idHex, out var p);
                        features.Add(new
                        {
                            type = "Feature",
                            id = GeometriaHex.Id(idHex),
                            geometry = GeometriaHex.Poligono(idHex),
                            properties = new
                            {
                                idHex = GeometriaHex.Id(idHex),
                                enRedVial = tieneRed,
                                origen = p?.Origen ?? (tieneRed ? "RedVial" : "WorldPop"),
                                poblacion = p?.Poblacion
                            }
                        });
                    }
                    geojson = new { type = "FeatureCollection", features };
                }

                return Results.Ok(new
                {
                    data = new
                    {
                        resumen = new
                        {
                            totalHexagonos = todas.Count,
                            enBaseDatos = poblacion.Count,
                            conRedVial = conRed,
                            soloCobertura = todas.Count - conRed,
                            expansionPanel = expansionManual,
                            truncado
                        },
                        presets = PresetsCobertura,
                        hexagonos = geojson
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapPost("/api/admin/hexagonos/expandir", (
            ExpandirHexagonosRequest? body,
            ClaimsPrincipal principal,
            IHexagonosRepository hexagonosRepo,
            AccesibilidadService accesibilidad,
            GrafoVigenteService grafos,
            DatosAnalisis datos,
            IConfiguration configuration,
            AuthAuditService audit,
            TimeProvider time,
            ILogger<AccesibilidadService> logger,
            CancellationToken ct) =>
            Seguro(logger, "la expansión de hexágonos H3", async () =>
            {
                if (body is null) return Problem(400, "Indicá el modo de expansión: preset, bbox, anillos o celdas.");
                var maxPorExpansion = Math.Clamp(
                    configuration.GetValue<int?>("CatalogoExterno:MaxHexagonosPorExpansion") ?? MaxHexagonosPorDefecto,
                    1,
                    AlertaH3.BBoxMaxCells);

                var (error, celdas) = ResolverCeldasExpansion(body, maxPorExpansion);
                if (error is not null) return Problem(400, error);
                if (celdas.Count == 0) return Problem(400, "La selección no generó ningún hexágono H3 válido.");

                var fuente = string.IsNullOrWhiteSpace(body.Fuente) ? "Expansión manual desde panel" : body.Fuente.Trim();
                if (fuente.Length > 300) fuente = fuente[..300];
                var hoy = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

                var resultado = await hexagonosRepo.ExpandirAsync(celdas, fuente, hoy, ct);
                datos.InvalidateHexagonos();

                var celdasRed = grafos.Estado is { } estado
                    ? accesibilidad.CeldasDeRed(estado.Grafo).Select(c => unchecked((long)c)).ToHashSet()
                    : new HashSet<long>();
                var conRed = celdas.Count(c => celdasRed.Contains(c));
                var sinRed = celdas.Count - conRed;

                audit.Record("AlertaHexagonosExpandidos", login: ActorDe(principal),
                    reason: $"modo:{body.Modo};solicitados:{celdas.Count};agregados:{resultado.Insertados};sinRed:{sinRed}");

                return Results.Ok(new
                {
                    data = new
                    {
                        solicitados = celdas.Count,
                        agregados = resultado.Insertados,
                        yaExistentes = resultado.YaExistentes,
                        conRedVial = conRed,
                        sinRedVial = sinRed,
                        requiereRecompilarGrafo = sinRed > 0,
                        nota = sinRed > 0
                            ? $"Se incorporaron {resultado.Insertados} hexágonos nuevos. {sinRed} celdas están fuera del grafo vial actual: quedan activas como cobertura y concentración; para calcular tiempos viales en esa zona recompilá el archivo `.graph` con `--bbox gran-santa-cruz`."
                            : $"Se incorporaron {resultado.Insertados} hexágonos nuevos; todas las celdas ya cuentan con cobertura de red vial."
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy)
            .RequireRateLimiting(AccountRateLimits.PorCuenta);

        app.MapPost("/api/admin/hexagonos/quitar-expansion", (
            QuitarExpansionRequest? body,
            ClaimsPrincipal principal,
            IHexagonosRepository hexagonosRepo,
            DatosAnalisis datos,
            IConfiguration configuration,
            AuthAuditService audit,
            ILogger<AccesibilidadService> logger,
            CancellationToken ct) =>
            Seguro(logger, "el retiro de hexágonos expandidos", async () =>
            {
                if (body is null) return Problem(400, "Indicá las celdas o el rectángulo de expansión a retirar.");
                var maxPorExpansion = Math.Clamp(
                    configuration.GetValue<int?>("CatalogoExterno:MaxHexagonosPorExpansion") ?? MaxHexagonosPorDefecto,
                    1,
                    AlertaH3.BBoxMaxCells);

                List<long> celdas;
                if (body.Celdas is { Length: > 0 })
                {
                    if (!ParsearCeldasHex(body.Celdas, maxPorExpansion, out celdas, out var err)) return Problem(400, err!);
                }
                else if (body.Bbox is { } b)
                {
                    if (!ValidarBboxBolivia(b, out var err)) return Problem(400, err!);
                    try
                    {
                        celdas = AlertaH3.CellsInBBox(b.Sur, b.Oeste, b.Norte, b.Este, 9, maxPorExpansion)
                            .Select(c => unchecked((long)c)).ToList();
                    }
                    catch (AlertaException ex)
                    {
                        return Problem(400, ex.Message);
                    }
                }
                else
                {
                    return Problem(400, "Indicá al menos una celda o un rectángulo bbox.");
                }

                var eliminados = await hexagonosRepo.EliminarExpansionAsync(celdas, ct);
                datos.InvalidateHexagonos();
                audit.Record("AlertaHexagonosRetirados", login: ActorDe(principal), reason: $"solicitados:{celdas.Count};eliminados:{eliminados}");
                return Results.Ok(new
                {
                    data = new
                    {
                        eliminados,
                        nota = "Solo se retiran hexágonos agregados manualmente desde el panel; las celdas con población base (WorldPop) se conservan."
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy)
            .RequireRateLimiting(AccountRateLimits.PorCuenta);

        return app;
    }

    private static (string? Error, TipoServicioCatalogo? Modelo) ValidarTipo(TipoServicioRequest? body, string? codigoUrl, bool esSistema = false)
    {
        if (body is null) return ("Enviá los datos de la categoría.", null);
        var codigo = (codigoUrl ?? body.Codigo)?.Trim();
        if (string.IsNullOrWhiteSpace(codigo) || !CodigoValido.IsMatch(codigo))
            return ("El código debe empezar con una letra y tener entre 2 y 32 caracteres alfanuméricos (sin espacios).", null);
        var nombre = body.Nombre?.Trim();
        if (string.IsNullOrWhiteSpace(nombre) || nombre.Length > 80)
            return ("Indicá un nombre de hasta 80 caracteres.", null);
        var descripcion = string.IsNullOrWhiteSpace(body.Descripcion) ? null : body.Descripcion.Trim();
        if (descripcion is { Length: > 250 }) return ("La descripción puede tener hasta 250 caracteres.", null);
        var icono = string.IsNullOrWhiteSpace(body.Icono) ? "map-pin" : body.Icono.Trim();
        if (icono.Length > 40) return ("El nombre del ícono puede tener hasta 40 caracteres.", null);
        var color = string.IsNullOrWhiteSpace(body.ColorHex) ? "#0ea5e9" : body.ColorHex.Trim();
        if (!ColorValido.IsMatch(color)) return ("Indicá un color hexadecimal válido, por ejemplo #0284c7.", null);
        var osm = string.IsNullOrWhiteSpace(body.TagOsmQuery) ? null : body.TagOsmQuery.Trim();
        if (osm is { Length: > 300 }) return ("La consulta OSM puede tener hasta 300 caracteres.", null);
        var orden = Math.Clamp(body.Orden ?? 100, 1, 9999);

        return (null, new TipoServicioCatalogo(
            codigo, nombre, descripcion, icono, color,
            body.EnAccesibilidad ?? false, osm, orden, body.Activo ?? true, esSistema));
    }

    private static (string? Error, ServicioWriteModel? Modelo) ValidarServicio(ServicioRequest? body, IReadOnlyList<TipoServicioCatalogo> tipos)
    {
        if (body is null) return ("Enviá los datos del servicio.", null);
        var tipo = tipos.FirstOrDefault(t => string.Equals(t.Codigo, body.Tipo?.Trim(), StringComparison.OrdinalIgnoreCase))?.Codigo;
        if (tipo is null) return ("Indicá una categoría de servicio válida.", null);
        var nombre = body.Nombre?.Trim();
        if (string.IsNullOrWhiteSpace(nombre) || nombre.Length > 255)
            return ("Indicá el nombre del punto o establecimiento (hasta 255 caracteres).", null);
        if (body.Lat is not { } lat || body.Lon is not { } lon || !CoordenadaEnBolivia(lat, lon))
            return ("Indicá coordenadas válidas dentro de Bolivia (latitud entre -23 y -9, longitud entre -70 y -57).", null);

        var direccion = LimpiarTexto(body.Direccion, 300);
        var zona = LimpiarTexto(body.ReferenciaZona, 150);
        var telefono = LimpiarTexto(body.Telefono, 80);
        var horario = LimpiarTexto(body.Horario, 120);
        var notas = LimpiarTexto(body.Notas, 500);
        var fuente = LimpiarTexto(body.Fuente, 300);
        var estado = string.IsNullOrWhiteSpace(body.EstadoOperativo)
            ? EstadosOperativosServicio.Operativo
            : EstadosOperativosServicio.Normalizar(body.EstadoOperativo);
        if (estado is null)
            return ("Estado operativo inválido. Usá Operativo, Parcial, FueraDeServicio o PorVerificar.", null);

        string? metaJson = null;
        if (body.Metadatos is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } meta)
        {
            if (meta.ValueKind != JsonValueKind.Object)
                return ("Los metadatos adicionales deben enviarse como un objeto JSON.", null);
            metaJson = meta.GetRawText();
            if (metaJson.Length > 4000) return ("Los metadatos adicionales superan el límite de 4000 caracteres.", null);
        }

        return (null, new ServicioWriteModel(
            tipo, nombre, lat, lon, direccion, zona, telefono, horario,
            estado, notas, metaJson, body.VerificadoManual ?? true, fuente));
    }

    private static string? LimpiarTexto(string? texto, int max)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var limpio = texto.Trim();
        return limpio.Length <= max ? limpio : limpio[..max];
    }

    private static bool ValidarBboxBolivia(BboxRequest b, out string? error)
    {
        error = null;
        if (!CoordenadaEnBolivia(b.Sur, b.Oeste) || !CoordenadaEnBolivia(b.Norte, b.Este) || b.Sur > b.Norte || b.Oeste > b.Este)
        {
            error = "El rectángulo bbox debe estar dentro de Bolivia con sur <= norte y oeste <= este.";
            return false;
        }
        return true;
    }

    private static bool ParsearCeldasHex(string[] raw, int max, out List<long> celdas, out string? error)
    {
        celdas = [];
        error = null;
        if (raw.Length > max)
        {
            error = $"Podés seleccionar hasta {max} hexágonos por operación.";
            return false;
        }
        foreach (var item in raw)
        {
            if (string.IsNullOrWhiteSpace(item) || !ulong.TryParse(item.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var cell))
            {
                error = $"Celda H3 inválida: «{item}».";
                return false;
            }
            if (((cell >> 52) & 0xFu) != 9u)
            {
                error = $"La celda H3 «{item}» no es de resolución 9.";
                return false;
            }
            try
            {
                _ = AlertaH3.CellBoundary(cell);
            }
            catch (AlertaException)
            {
                error = $"Índice H3 inválido: «{item}».";
                return false;
            }
            celdas.Add(unchecked((long)cell));
        }
        return true;
    }

    private static (string? Error, List<long> Celdas) ResolverCeldasExpansion(ExpandirHexagonosRequest body, int maxCells)
    {
        var modo = body.Modo?.Trim().ToLowerInvariant();
        if (modo == "preset")
        {
            var preset = PresetsCobertura.FirstOrDefault(p => string.Equals(p.Codigo, body.Preset?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (preset is null) return ("Preset no válido. Usá santa-cruz o gran-santa-cruz.", []);
            try
            {
                var ids = AlertaH3.CellsInBBox(preset.Sur, preset.Oeste, preset.Norte, preset.Este, 9, maxCells);
                return (null, ids.Select(c => unchecked((long)c)).ToList());
            }
            catch (AlertaException ex)
            {
                return (ex.Message, []);
            }
        }

        if (modo == "bbox")
        {
            if (body.Bbox is not { } b) return ("Indicá el rectángulo bbox (sur, oeste, norte, este).", []);
            if (!ValidarBboxBolivia(b, out var err)) return (err, []);
            try
            {
                var ids = AlertaH3.CellsInBBox(b.Sur, b.Oeste, b.Norte, b.Este, 9, maxCells);
                return (null, ids.Select(c => unchecked((long)c)).ToList());
            }
            catch (AlertaException ex)
            {
                return (ex.Message, []);
            }
        }

        if (modo == "anillos")
        {
            if (body.Lat is not { } lat || body.Lon is not { } lon || !CoordenadaEnBolivia(lat, lon))
                return ("Indicá un punto válido dentro de Bolivia para expandir por anillos.", []);
            var k = body.AnillosK ?? 2;
            if (k < 0 || k > AlertaH3.GridDiskMaxK)
                return ($"La cantidad de anillos debe estar entre 0 y {AlertaH3.GridDiskMaxK}.", []);
            var centro = AlertaH3.Cell(lat, lon, 9);
            var disco = AlertaH3.GridDisk(centro, k);
            return (null, disco.Select(c => unchecked((long)c)).ToList());
        }

        if (modo == "celdas")
        {
            if (body.Celdas is not { Length: > 0 }) return ("Indicá al menos una celda H3.", []);
            return ParsearCeldasHex(body.Celdas, maxCells, out var lista, out var err) ? (null, lista) : (err, []);
        }

        return ("Modo inválido. Usá preset, bbox, anillos o celdas.", []);
    }
}
