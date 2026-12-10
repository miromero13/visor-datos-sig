using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VisorDatosSig.Api;

public sealed record ValidarIncidenteRequest(int? IdTipo, double? VigenciaHoras, DateTimeOffset? VigenteHasta, bool? HastaResolver, long[]? Tramos, string? TipoRestriccion = null);
public sealed record DerivarIncidenteRequest(int? IdEntidad);
public sealed record RechazarIncidenteRequest(string? Motivo);
public sealed record FusionarIncidenteRequest(Guid? IdIncidenteDestino);
public sealed record EntidadRequest(string? Nombre, string? CanalOficialUrl, string? CanalOficialTexto, bool? Verificado, string? FuenteVerificacion, bool? Activa);
public sealed record TipoIncidenteRequest(int? FactorPenalizacion, int? RadioPenalizacionM, int? VigenciaPorDefectoHoras)
{
    // Undefined when omitted; null and an integer are distinct requests.
    public JsonElement Prioridad { get; init; }

    /// <summary>T74 / S34: undefined when omitted (keeps the saved switch); only true or false are accepted.</summary>
    public JsonElement GeneraOrdenCuadrilla { get; init; }
}
public sealed record RevalidarRestriccionRequest(string? Accion, long[]? Tramos);

/// <summary>
/// Incidents API (plan Etapa 5, §8; PT-18..PT-20, PT-41, PT-42, PT-51): citizen report and own reports, public map and
/// catalog, team inbox, photos, state transitions, restrictions that could not be re-mapped, admin catalog and the
/// <c>/hubs/operacion</c> hub. See <c>backend/docs/incidentes.md</c>.
/// </summary>
public static class IncidenteEndpoints
{
    public const string LimiteReportes = "incidentes";
    private const string NoDisponible = "Los incidentes no están disponibles. Volvé a intentar en unos minutos.";
    private const string TipoInvalido = "Elegí un tipo de incidente del catálogo.";
    private const string UbicacionInvalida = "Indicá la ubicación del incidente con lat y lon.";
    private const string FotoInvalida = "La foto debe ser una imagen JPEG, PNG o WebP.";
    private const string FotoGrande = "La foto supera el tamaño máximo de 20 MB.";
    private const string DescripcionLarga = "La descripción puede tener hasta 500 caracteres.";
    private const string BboxInvalido = "bbox debe ser minLon,minLat,maxLon,maxLat en grados (WGS 84).";
    private const string CuerpoInvalido = "Mandá el reporte como multipart/form-data (con foto opcional) o como JSON.";
    private const string CategoriaInvalida = "Categoría no válida. Usá AguaDrenaje, TransitoVias, ServiciosLimpieza o Riesgo.";
    public const string CabeceraIdempotencia = "Idempotency-Key";
    public const string CabeceraRepetida = "Idempotent-Replayed";
    public const int MaxClaveIdempotencia = 100;
    /// <summary>Most recent pending reports compared by <c>GET /api/incidentes/duplicados</c>.</summary>
    public const int MaxPendientesDuplicados = 1000;
    private const string ClaveInvalida = "Idempotency-Key debe tener de 1 a 100 caracteres visibles, sin espacios.";
    private const string ClaveConOtroReporte = "Esta clave de idempotencia ya se usó con otro reporte. Generá una clave nueva para un reporte nuevo.";
    private const string AccionRevalidarInvalida = "Indicá la acción: remapear (con los tramos nuevos) o expirar.";
    private const string RevalidarSinTramos = "Indicá los tramos de la red vigente a los que pasa la restricción.";
    private const string ExpirarConTramos = "Para expirar no indiques tramos.";
    private const string NoPendienteDeRevalidar = "La restricción no existe o ya no está pendiente de re-validar.";

    public static IServiceCollection AddAlertaIncidentes(this IServiceCollection services, IConfiguration configuration)
    {
        var options = IncidenteOptions.From(configuration);
        services.TryAddSingleton(options);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<AuthAuditService>();
        // SQL Server storage (script 14). Tests register an in-memory implementation before calling this method.
        services.TryAddSingleton<IIncidenteRepository, SqlIncidenteRepository>();
        // T47: photos in the folder (default) or in the S3 bucket (Almacenamiento__Proveedor=S3).
        services.AddAlmacenamientoFotos(configuration);
        services.TryAddSingleton<OperacionConexiones>();
        // S30 C5: every hub publication is also stored (script 23); without a connection string nothing is stored.
        services.TryAddSingleton<IEventosOperacionRepository, SqlEventosOperacionRepository>();
        services.TryAddSingleton<IOperacionEventos, SignalROperacionEventos>();
        services.TryAddSingleton<IncidenteService>();
        // D19, V21: account deletion unlinks the account's incidents and keeps them.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICuentaDatosEliminables, IncidentesDeCuenta>());
        services.AddHostedService<IncidenteExpiracionHostedService>();
        services.AddSignalR();
        services.Configure<RateLimiterOptions>(o => o.AddPorCuentaPolicy(LimiteReportes, options.ReportesPermitidos, options.VentanaReportes));
        return services;
    }

    private static IResult Problem(int status, string detail) =>
        Results.Problem(statusCode: status, title: status switch
        {
            400 => "Bad Request", 404 => "Not Found", 409 => "Conflict", 422 => "Unprocessable Entity", 503 => "Service Unavailable",
            _ => ((HttpStatusCode)status).ToString()
        }, detail: detail);

    private static IResult Resultado(ResultadoIncidente r, Func<Incidente, IReadOnlyList<RestriccionTramo>, object> ok) => r.Estado switch
    {
        ResultadoAccion.Ok => Results.Ok(new { data = ok(r.Incidente!, r.Restricciones), meta = new { } }),
        ResultadoAccion.NoEncontrado => Problem(404, r.Mensaje!),
        ResultadoAccion.Conflicto => Problem(409, r.Mensaje!),
        ResultadoAccion.SinGrafo => Problem(503, r.Mensaje!),
        _ => Problem(400, r.Mensaje!)
    };

    /// <summary>
    /// The <c>Idempotency-Key</c> header: absent → (false, null); present and valid (one value, 1 to 100 visible ASCII
    /// characters, no spaces) → (false, key); present and invalid → (true, null).
    /// </summary>
    private static (bool Invalida, string? Clave) LeerClave(HttpRequest request)
    {
        if (!request.Headers.TryGetValue(CabeceraIdempotencia, out var valores)) return (false, null);
        var clave = valores.Count == 1 ? valores[0] : null;
        if (clave is null || clave.Length is 0 or > MaxClaveIdempotencia || clave.Any(c => c is < '!' or > '~')) return (true, null);
        return (false, clave);
    }

    /// <summary>SHA-256 (hex) of the parsed report, so a retry is recognized whatever the body encoding; the photo counts by the hash of its uploaded bytes.</summary>
    private static string HashReporte(int idTipo, double lat, double lon, string? descripcion, byte[]? foto)
    {
        var fotoHash = foto is null ? null : Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(foto));
        var canonico = JsonSerializer.SerializeToUtf8Bytes(new object?[] { idTipo, lat, lon, descripcion, fotoHash });
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(canonico));
    }

    private static object ReporteDto(Incidente incidente, TipoIncidente? tipo) => new
    {
        id = incidente.IdIncidente,
        codigoSeguimiento = incidente.CodigoSeguimiento,
        estado = incidente.Estado,
        idTipo = incidente.IdTipo,
        tipo = tipo?.Nombre,
        categoria = tipo?.Categoria,
        fechaReporte = incidente.FechaReporte,
        tieneFoto = incidente.TieneFoto
    };

    /// <summary>The team DTO plus <c>barrio</c> (inbox items only; other payloads keep their shape).</summary>
    private static System.Text.Json.Nodes.JsonObject ConBarrio(object dto, string? barrio)
    {
        var item = JsonSerializer.SerializeToNode(dto, JsonSerializerOptions.Web)!.AsObject();
        item["barrio"] = barrio;
        return item;
    }

    private static bool Coordenada(string? texto, double min, double max, out double valor) =>
        double.TryParse(texto, NumberStyles.Float, CultureInfo.InvariantCulture, out valor) && double.IsFinite(valor) && valor >= min && valor <= max;

    /// <summary>Wraps a handler: storage failures become a fixed 503 (the SQL detail only goes to the log).</summary>
    private static async Task<IResult> Seguro(ILogger logger, string operacion, Func<Task<IResult>> handler)
    {
        try
        {
            return await handler();
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not BadHttpRequestException and not JsonException)
        {
            logger.LogError(exception, "AlertaIncidentes: falló {Operacion}.", operacion);
            return Problem(503, NoDisponible);
        }
    }

    public static IEndpointRouteBuilder MapAlertaIncidentes(this IEndpointRouteBuilder app)
    {
        // ---- Ciudadano ----

        app.MapPost("/api/incidentes", (HttpRequest request, HttpResponse response, System.Security.Claims.ClaimsPrincipal principal, IncidenteService servicio, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el reporte", async () =>
            {
                var idCuenta = JwtTokenService.CuentaIdFromPrincipal(principal);
                var (claveInvalida, claveIdempotencia) = LeerClave(request);
                if (claveInvalida) return Problem(400, ClaveInvalida);
                string? idTipoTexto, latTexto, lonTexto, descripcion;
                IFormFile? archivo = null;
                if (request.HasFormContentType)
                {
                    var form = await request.ReadFormAsync(cancellationToken);
                    (idTipoTexto, latTexto, lonTexto, descripcion) = (form["idTipo"], form["lat"], form["lon"], form["descripcion"]);
                    archivo = form.Files.GetFile("foto");
                }
                else
                {
                    JsonDocument json;
                    try { json = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken); }
                    catch (JsonException) { return Problem(400, CuerpoInvalido); }
                    using var _ = json;
                    string? Campo(string nombre) => json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty(nombre, out var v) && v.ValueKind != JsonValueKind.Null
                        ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText())
                        : null;
                    (idTipoTexto, latTexto, lonTexto, descripcion) = (Campo("idTipo"), Campo("lat"), Campo("lon"), Campo("descripcion"));
                }

                var tipos = await servicio.TiposAsync(cancellationToken);
                if (!int.TryParse(idTipoTexto, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idTipo) || !tipos.TryGetValue(idTipo, out var tipo)) return Problem(400, TipoInvalido);
                if (!Coordenada(latTexto, -90, 90, out var lat) || !Coordenada(lonTexto, -180, 180, out var lon)) return Problem(400, UbicacionInvalida);
                descripcion = string.IsNullOrWhiteSpace(descripcion) ? null : descripcion.Trim();
                if (descripcion is { Length: > IncidenteOptions.MaxDescripcion }) return Problem(400, DescripcionLarga);

                SanitizedEvidenceImage? foto = null;
                byte[]? subida = null;
                if (archivo is { Length: > 0 })
                {
                    if (archivo.Length > IncidenteOptions.MaxFotoBytes) return Problem(400, FotoGrande);
                    using var buffer = new MemoryStream((int)archivo.Length);
                    await archivo.CopyToAsync(buffer, cancellationToken);
                    subida = buffer.ToArray();
                    // S2: structure-based detection and metadata stripping (EXIF/GPS, XMP, comments).
                    foto = EvidenceImage.Sanitize(subida);
                    if (foto is null) return Problem(400, FotoInvalida);
                }

                var idempotencia = claveIdempotencia is null ? null : new ClaveIdempotencia(claveIdempotencia, HashReporte(tipo.IdTipo, lat, lon, descripcion, subida));
                var reporte = await servicio.ReportarAsync(idCuenta, tipo, lat, lon, descripcion, foto, cancellationToken, idempotencia);
                switch (reporte.Resultado)
                {
                    case ResultadoReporte.ClaveConOtroReporte:
                        return Problem(422, ClaveConOtroReporte);
                    case ResultadoReporte.Repetido:
                        // A retry of the same report: the original incident (its current state), nothing new is created.
                        response.Headers[CabeceraRepetida] = "true";
                        return Results.Ok(new { data = ReporteDto(reporte.Incidente!, tipos.GetValueOrDefault(reporte.Incidente!.IdTipo)), meta = new { } });
                    default:
                        return Results.Created("/api/incidentes/mios", new { data = ReporteDto(reporte.Incidente!, tipo), meta = new { } });
                }
            }))
            .RequireAuthorization(ApiAuthentication.AlertaCuentaPolicy)
            .RequireRateLimiting(LimiteReportes)
            .DisableAntiforgery();

        app.MapGet("/api/incidentes/mios", (System.Security.Claims.ClaimsPrincipal principal, IIncidenteRepository repositorio, IncidenteService servicio, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "mis reportes", async () =>
            {
                var idCuenta = JwtTokenService.CuentaIdFromPrincipal(principal);
                var tipos = await servicio.TiposAsync(cancellationToken);
                var entidades = await servicio.EntidadesAsync(cancellationToken);
                var propios = await repositorio.ListarDeCuentaAsync(idCuenta, cancellationToken);
                return Results.Ok(new
                {
                    data = new { items = propios.Select(i => IncidenteDtos.Propio(i, tipos.GetValueOrDefault(i.IdTipo), Entidad(i, entidades))) },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaCuentaPolicy);

        // ---- Público (D24) ----

        app.MapGet("/api/public/incidentes", (string? bbox, string? categoria, IIncidenteRepository repositorio, IncidenteService servicio, IncidenteOptions options, TimeProvider time, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el mapa público", async () =>
            {
                Bbox? caja = null;
                if (!string.IsNullOrWhiteSpace(bbox) && (caja = Bbox.Parse(bbox)) is null) return Problem(400, BboxInvalido);
                string? cat = null;
                if (!string.IsNullOrWhiteSpace(categoria) && (cat = CategoriasIncidente.Normalizar(categoria)) is null) return Problem(400, CategoriaInvalida);
                var tipos = await servicio.TiposAsync(cancellationToken);
                var idTipos = cat is null ? [] : tipos.Values.Where(t => t.Categoria == cat).Select(t => t.IdTipo).ToArray();
                var entidades = await servicio.EntidadesAsync(cancellationToken);
                // Principle 7 (D25): only Validado and Derivado; never photo, account, description or tracking code.
                var lista = await repositorio.ListarPublicosAsync(caja, idTipos, time.GetUtcNow(), options.MaxPublicos, cancellationToken);
                return Results.Ok(new
                {
                    data = new { type = "FeatureCollection", features = lista.Select(i => IncidenteDtos.Publico(i, tipos.GetValueOrDefault(i.IdTipo), Entidad(i, entidades))) },
                    meta = new { }
                });
            }))
            .RequireRateLimiting(AccountRateLimits.PublicoPorIp);

        app.MapGet("/api/public/tipos-incidente", (IncidenteService servicio, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el catálogo", async () =>
            {
                var tipos = (await servicio.TiposAsync(cancellationToken)).Values.OrderBy(t => t.IdTipo).ToList();
                return Results.Ok(new
                {
                    data = new
                    {
                        categorias = CategoriasIncidente.Todas.Select(c => new
                        {
                            categoria = c,
                            nombre = CategoriasIncidente.Nombre(c),
                            tipos = tipos.Where(t => t.Categoria == c).Select(t => new
                            {
                                idTipo = t.IdTipo,
                                codigo = t.Codigo,
                                nombre = t.Nombre,
                                restriccionRuteo = t.RestriccionRuteo,
                                vigenciaPorDefectoHoras = t.VigenciaPorDefectoHoras,
                                vigenciaHastaResolver = t.VigenciaHastaResolver,
                                muestraAvisoSeguridad = t.MuestraAvisoSeguridad,
                                // T74 / S34: the Sala offers «Crear orden» only for types with the switch on.
                                generaOrdenCuadrilla = t.GeneraOrdenCuadrilla
                            })
                        }),
                        // P13: emergency numbers are published only after verification with official sources.
                        avisoSeguridad = new { texto = CatalogoIncidentes.AvisoSeguridad, numerosEmergencia = Array.Empty<object>(), numerosVerificados = false }
                    },
                    meta = new { }
                });
            }))
            .RequireRateLimiting(AccountRateLimits.PublicoPorIp);

        // ---- Equipo ----

        app.MapGet("/api/incidentes", (string? estado, string? categoria, int? idTipo, string? bbox, int? page, int? pageSize, string? orden, IIncidenteRepository repositorio, IncidenteService servicio, RestriccionService restricciones, GrafoVigenteService grafos, IBarrioOsmRepository barriosOsm, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la bandeja", async () =>
            {
                var estados = new List<string>();
                foreach (var valor in (string.IsNullOrWhiteSpace(estado) ? EstadosIncidente.Pendiente : estado).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var normalizado = EstadosIncidente.Normalizar(valor);
                    if (normalizado is null) return Problem(400, $"Estado no válido: {valor}. Estados: {string.Join(", ", EstadosIncidente.Todos)}.");
                    if (!estados.Contains(normalizado)) estados.Add(normalizado);
                }
                var porPrioridad = string.Equals(orden, "prioridad", StringComparison.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(orden) && !porPrioridad) return Problem(400, "El único orden admitido es prioridad.");
                if (porPrioridad && (estados.Count != 1 || estados[0] != EstadosIncidente.Pendiente))
                    return Problem(400, "orden=prioridad solo está disponible para incidentes pendientes.");

                Bbox? caja = null;
                if (!string.IsNullOrWhiteSpace(bbox) && (caja = Bbox.Parse(bbox)) is null) return Problem(400, BboxInvalido);
                string? cat = null;
                if (!string.IsNullOrWhiteSpace(categoria) && (cat = CategoriasIncidente.Normalizar(categoria)) is null) return Problem(400, CategoriaInvalida);
                var tipos = await servicio.TiposAsync(cancellationToken);
                var idTipos = tipos.Values.Where(t => (cat is null || t.Categoria == cat) && (idTipo is null || t.IdTipo == idTipo)).Select(t => t.IdTipo).ToArray();
                if ((cat is not null || idTipo is not null) && idTipos.Length == 0)
                    idTipos = [-1]; // a filter that matches no type matches no incident
                var filtro = new FiltroIncidentes(estados, idTipos, caja, Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? 50, 1, 200), porPrioridad);
                var pagina = await repositorio.ListarAsync(filtro, cancellationToken);
                var entidades = await servicio.EntidadesAsync(cancellationToken);
                int? sinRemapear;
                try { sinRemapear = (await restricciones.ListarSinRemapearAsync(cancellationToken)).Count; }
                catch (GrafoNoDisponibleException) { sinRemapear = null; }
                // T64: one batch for the whole page; null without a graph, a load or a place in range.
                var barrios = await BarriosOsm.LeerOpcionalesAsync(barriosOsm, grafos.Estado?.Grafo, pagina.Items.Select(i => (i.Lat, i.Lon)).ToList(), logger, cancellationToken);
                return Results.Ok(new
                {
                    data = new
                    {
                        items = pagina.Items.Select((i, k) => ConBarrio(IncidenteDtos.Equipo(i, tipos.GetValueOrDefault(i.IdTipo), Entidad(i, entidades)), barrios?[k])),
                        total = pagina.Total,
                        page = pagina.Page,
                        pageSize = pagina.PageSize,
                        restriccionesSinRemapear = sinRemapear
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaEquipoPolicy);

        // S30 C3: pending pairs that look like the same incident (same rule as the detail's fusion suggestion, 400 m and 60 min).
        app.MapGet("/api/incidentes/duplicados", (IIncidenteRepository repositorio, IncidenteService servicio, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "los duplicados", async () =>
            {
                var pendientes = await repositorio.ListarAsync(new FiltroIncidentes([EstadosIncidente.Pendiente], [], null, 1, MaxPendientesDuplicados), cancellationToken);
                var tipos = await servicio.TiposAsync(cancellationToken);
                return Results.Ok(new
                {
                    data = new
                    {
                        items = ReglaDuplicados.Pares(pendientes.Items).Select(p => new
                        {
                            a = IncidenteDtos.Equipo(p.A, tipos.GetValueOrDefault(p.A.IdTipo), null),
                            b = IncidenteDtos.Equipo(p.B, tipos.GetValueOrDefault(p.B.IdTipo), null),
                            distanciaM = p.DistanciaM,
                            minutosDiferencia = p.MinutosDiferencia
                        })
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapGet("/api/incidentes/{id:guid}", (Guid id, IIncidenteRepository repositorio, IncidenteService servicio, RestriccionService restricciones, GrafoVigenteService grafos, ITramoMetadatosRepository tramos, IBarrioOsmRepository barriosOsm, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el detalle", async () =>
            {
                var incidente = await repositorio.ObtenerAsync(id, cancellationToken);
                if (incidente is null) return Problem(404, "El incidente no existe.");
                var tipos = await servicio.TiposAsync(cancellationToken);
                var tipo = tipos.GetValueOrDefault(incidente.IdTipo);
                var entidades = await servicio.EntidadesAsync(cancellationToken);
                var pendiente = incidente.Estado == EstadosIncidente.Pendiente;
                GrafoCargado? grafo = null;
                IReadOnlyList<long> sugeridos = [];
                if (pendiente && tipo is not null)
                {
                    // The suggestion service reads the current graph internally. Retry a hot swap
                    // rather than pairing its ids with a different graph (ids may be reused).
                    for (var intento = 0; ; intento++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        grafo = grafos.Estado?.Grafo;
                        sugeridos = servicio.TramosSugeridos(incidente, tipo);
                        if (ReferenceEquals(grafo, grafos.Estado?.Grafo)) break;
                        if (intento == 1) return Problem(503, "El grafo vial se está actualizando. Volvé a intentar en unos minutos.");
                    }
                }
                long[] idsConGeometria = grafo is null ? [] : sugeridos.Where(grafo.Geometria.ContainsKey).ToArray();
                var metadatos = await TramosMetadatos.LeerOpcionalesAsync(tramos, grafo, idsConGeometria, logger, cancellationToken);
                // T64: street = name of the suggested segment nearest to the report (null if unnamed); neighbourhood =
                // nearest OSM place of the same snapshot (the suggestions' graph, else the current one).
                var masCercano = grafo is null ? null : IncidenteService.TramoMasCercano(grafo.Geometria, idsConGeometria, incidente.Lat, incidente.Lon);
                var calle = masCercano is { } idCalle && metadatos?.GetValueOrDefault(idCalle)?.Nombre is { } nombre && !string.IsNullOrWhiteSpace(nombre) ? nombre : null;
                var barrio = (await BarriosOsm.LeerOpcionalesAsync(barriosOsm, grafo ?? grafos.Estado?.Grafo, [(incidente.Lat, incidente.Lon)], logger, cancellationToken))?[0];
                return Results.Ok(new
                {
                    data = new
                    {
                        incidente = IncidenteDtos.Equipo(incidente, tipo, Entidad(incidente, entidades)),
                        tramosSugeridos = sugeridos,
                        tramosSugeridosGeometria = new
                        {
                            type = "FeatureCollection",
                            features = TramosGeoJson.FeaturesConMetadatos(grafo, idsConGeometria, metadatos)
                        },
                        sugerenciaFusion = pendiente ? await servicio.SugerirFusionAsync(incidente, cancellationToken) : null,
                        restricciones = (await restricciones.ListarDeIncidenteAsync(id, cancellationToken)).Select(IncidenteDtos.Restriccion),
                        // S30 C1: what the type suggests and the factor (thousandths) a chosen Penalizacion would use.
                        tipoRestriccionSugerido = tipo is null ? null : ReglaRestriccion.Sugerido(tipo),
                        factorPenalizacion = tipo is null ? (int?)null : (int)ReglaRestriccion.Factor(tipo),
                        calle,
                        barrio
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaEquipoPolicy);

        app.MapGet("/api/incidentes/{id:guid}/foto", (Guid id, IIncidenteRepository repositorio, IncidenteFotoStore fotos, HttpContext context, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la foto", async () =>
            {
                var incidente = await repositorio.ObtenerAsync(id, cancellationToken);
                if (incidente is null) return Problem(404, "El incidente no existe.");
                if (!incidente.TieneFoto || await fotos.BuscarAsync(incidente.FotoClave!, cancellationToken) is not { } foto) return Problem(404, "El incidente no tiene foto.");
                context.Response.Headers.XContentTypeOptions = "nosniff";
                context.Response.Headers.CacheControl = "private, no-store";
                return Results.File(foto.Contenido, foto.ContentType);
            }))
            .RequireAuthorization(ApiAuthentication.AlertaEquipoPolicy);

        app.MapPost("/api/incidentes/{id:guid}/validar", (Guid id, ValidarIncidenteRequest? body, System.Security.Claims.ClaimsPrincipal principal, IncidenteService servicio, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la validación", async () =>
            {
                var solicitud = new SolicitudValidacion(body?.IdTipo, body?.VigenciaHoras, body?.VigenteHasta, body?.HastaResolver == true, body?.Tramos, body?.TipoRestriccion);
                var resultado = await servicio.ValidarAsync(id, JwtTokenService.CuentaIdFromPrincipal(principal), solicitud, cancellationToken);
                return await ConTipoAsync(servicio, resultado, cancellationToken);
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapPost("/api/incidentes/{id:guid}/derivar", (Guid id, DerivarIncidenteRequest? body, System.Security.Claims.ClaimsPrincipal principal, IncidenteService servicio, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la derivación", async () =>
                await ConTipoAsync(servicio, await servicio.DerivarAsync(id, JwtTokenService.CuentaIdFromPrincipal(principal), body?.IdEntidad, cancellationToken), cancellationToken)))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapPost("/api/incidentes/{id:guid}/rechazar", (Guid id, RechazarIncidenteRequest? body, System.Security.Claims.ClaimsPrincipal principal, IncidenteService servicio, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el rechazo", async () =>
                await ConTipoAsync(servicio, await servicio.RechazarAsync(id, JwtTokenService.CuentaIdFromPrincipal(principal), body?.Motivo, cancellationToken), cancellationToken)))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapPost("/api/incidentes/{id:guid}/fusionar", (Guid id, FusionarIncidenteRequest? body, System.Security.Claims.ClaimsPrincipal principal, IncidenteService servicio, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la fusión", async () =>
                await ConTipoAsync(servicio, await servicio.FusionarAsync(id, JwtTokenService.CuentaIdFromPrincipal(principal), body?.IdIncidenteDestino, cancellationToken), cancellationToken)))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapPost("/api/incidentes/{id:guid}/resolver", (Guid id, System.Security.Claims.ClaimsPrincipal principal, IncidenteService servicio, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la resolución", async () =>
                await ConTipoAsync(servicio, await servicio.ResolverAsync(id, JwtTokenService.CuentaIdFromPrincipal(principal), cancellationToken), cancellationToken)))
            .RequireAuthorization(ApiAuthentication.AlertaEquipoPolicy);

        app.MapGet("/api/restricciones/sin-remapear", (RestriccionService restricciones, IIncidenteRepository repositorio, IncidenteService servicio, GrafoVigenteService grafos, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "las restricciones sin re-mapear", async () =>
            {
                if (grafos.Estado is not { } estado) return Problem(503, RuteoEndpoints.SinGrafo);
                var lista = await restricciones.ListarSinRemapearAsync(cancellationToken);
                var tipos = await servicio.TiposAsync(cancellationToken);
                var items = new List<object>();
                foreach (var r in lista)
                {
                    var incidente = r.IdIncidente is { } idI ? await repositorio.ObtenerAsync(idI, cancellationToken) : null;
                    items.Add(new
                    {
                        idRestriccion = r.IdRestriccion,
                        idTramo = r.IdTramo,
                        idInstantanea = r.IdInstantanea,
                        tipo = r.Tipo.ToString(),
                        factor = r.Tipo == AlertaCore.RestrictionKind.Penalizacion ? (int?)r.Factor : null,
                        desde = r.Desde,
                        hasta = r.Hasta,
                        incidente = incidente is null ? null : new
                        {
                            id = incidente.IdIncidente,
                            codigoSeguimiento = incidente.CodigoSeguimiento,
                            estado = incidente.Estado,
                            tipo = tipos.GetValueOrDefault(incidente.IdTipo)?.Nombre,
                            lat = incidente.Lat,
                            lon = incidente.Lon
                        }
                    });
                }
                return Results.Ok(new { data = new { idInstantanea = estado.Grafo.Archivo.IdInstantanea, restricciones = items }, meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaEquipoPolicy);

        app.MapPost("/api/restricciones/{id:long}/revalidar", (long id, RevalidarRestriccionRequest? body, System.Security.Claims.ClaimsPrincipal principal, RestriccionService restricciones, GrafoVigenteService grafos, RuteoOptions ruteo, IOperacionEventos eventos, AuthAuditService audit, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la re-validación de la restricción", async () =>
            {
                if (grafos.Estado is null) return Problem(503, RuteoEndpoints.SinGrafo);
                var accion = body?.Accion?.Trim().ToLowerInvariant();
                IReadOnlyList<long>? tramos;
                switch (accion)
                {
                    case "remapear":
                        tramos = body!.Tramos?.Distinct().ToList();
                        if (tramos is not { Count: > 0 }) return Problem(400, RevalidarSinTramos);
                        if (tramos.Count > ruteo.MaxTramosPorConsulta) return Problem(400, $"Indicá hasta {ruteo.MaxTramosPorConsulta} tramos.");
                        break;
                    case "expirar":
                        if (body!.Tramos is { Length: > 0 }) return Problem(400, ExpirarConTramos);
                        tramos = null;
                        break;
                    default:
                        return Problem(400, AccionRevalidarInvalida);
                }

                ResultadoRevalidacion resultado;
                try { resultado = await restricciones.RevalidarAsync(id, tramos, cancellationToken); }
                catch (GrafoNoDisponibleException) { return Problem(503, RuteoEndpoints.SinGrafo); }
                if (resultado.Estado == EstadoRevalidacion.NoPendiente) return Problem(404, NoPendienteDeRevalidar);
                if (resultado.Estado == EstadoRevalidacion.TramoDesconocido) return Problem(400, $"El tramo {resultado.TramoDesconocido} no existe en el grafo vigente.");

                var anterior = resultado.Anterior!;
                audit.Record("AlertaRestriccionRevalidada", login: "cuenta:" + JwtTokenService.CuentaIdFromPrincipal(principal),
                    reason: $"restriccion:{anterior.IdRestriccion};accion:{accion};incidente:{anterior.IdIncidente};tramos:{string.Join(",", resultado.Nuevas.Select(n => n.IdTramo))}");
                if (resultado.Nuevas.Count > 0)
                    await eventos.PublicarAsync(EventosOperacion.RestriccionActivada, new { idIncidente = anterior.IdIncidente, restricciones = resultado.Nuevas.Select(IncidenteDtos.Restriccion) }, EventosOperacion.Equipo, cancellationToken);
                await eventos.PublicarAsync(EventosOperacion.RestriccionLevantada, new { idIncidente = anterior.IdIncidente, idsRestriccion = new[] { anterior.IdRestriccion } }, EventosOperacion.Equipo, cancellationToken);
                return Results.Ok(new { data = new { restriccion = IncidenteDtos.Restriccion(anterior), nuevas = resultado.Nuevas.Select(IncidenteDtos.Restriccion) }, meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapGet("/api/entidades/activas", (IIncidenteRepository repositorio, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "las entidades activas", async () =>
                Results.Ok(new
                {
                    // For deriving (Validador, Administrador): only active entities and only what the public label shows.
                    data = new
                    {
                        items = (await repositorio.ListarEntidadesAsync(cancellationToken)).Where(e => e.Activa).Select(e => new
                        {
                            idEntidad = e.IdEntidad,
                            nombre = e.Nombre,
                            canalOficialUrl = e.CanalOficialUrl,
                            canalOficialTexto = e.CanalOficialTexto,
                            verificado = e.Verificado
                        })
                    },
                    meta = new { }
                })))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        // ---- Administración ----

        app.MapGet("/api/admin/entidades", (IIncidenteRepository repositorio, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "las entidades", async () =>
                Results.Ok(new { data = new { items = (await repositorio.ListarEntidadesAsync(cancellationToken)).Select(EntidadDto) }, meta = new { } })))
            .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        app.MapPost("/api/admin/entidades", (EntidadRequest body, System.Security.Claims.ClaimsPrincipal principal, IIncidenteRepository repositorio, AuthAuditService audit, TimeProvider time, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el alta de la entidad", async () =>
            {
                var (datos, problema) = Entidad(body);
                if (problema is not null) return problema;
                var creada = await repositorio.CrearEntidadAsync(datos!, time.GetUtcNow(), cancellationToken);
                audit.Record("AlertaEntidadCreada", login: "cuenta:" + JwtTokenService.CuentaIdFromPrincipal(principal), reason: $"entidad:{creada.IdEntidad}");
                return Results.Created($"/api/admin/entidades/{creada.IdEntidad}", new { data = EntidadDto(creada), meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        app.MapPut("/api/admin/entidades/{id:int}", (int id, EntidadRequest body, System.Security.Claims.ClaimsPrincipal principal, IIncidenteRepository repositorio, AuthAuditService audit, TimeProvider time, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el cambio de la entidad", async () =>
            {
                var (datos, problema) = Entidad(body);
                if (problema is not null) return problema;
                var actualizada = await repositorio.ActualizarEntidadAsync(id, datos!, time.GetUtcNow(), cancellationToken);
                if (actualizada is null) return Problem(404, "La entidad no existe.");
                audit.Record("AlertaEntidadActualizada", login: "cuenta:" + JwtTokenService.CuentaIdFromPrincipal(principal), reason: $"entidad:{id};verificado:{actualizada.Verificado};activa:{actualizada.Activa}");
                return Results.Ok(new { data = EntidadDto(actualizada), meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        // T35: the saved defaults of every type (factor, radius, default duration, priority, crew-order switch), so the administration shows them.
        app.MapGet("/api/admin/tipos-incidente", (IIncidenteRepository repositorio, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "los tipos de incidente", async () =>
                Results.Ok(new { data = new { items = (await repositorio.ListarTiposAsync(cancellationToken)).OrderBy(t => t.IdTipo).Select(TipoDto) }, meta = new { } })))
            .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        app.MapPut("/api/admin/tipos-incidente/{id:int}", (int id, TipoIncidenteRequest body, System.Security.Claims.ClaimsPrincipal principal, IIncidenteRepository repositorio, AuthAuditService audit, TimeProvider time, ILogger<IncidenteService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el cambio del tipo", async () =>
            {
                var tipo = (await repositorio.ListarTiposAsync(cancellationToken)).FirstOrDefault(t => t.IdTipo == id);
                if (tipo is null) return Problem(404, "El tipo de incidente no existe.");
                if ((body.FactorPenalizacion is not null || body.RadioPenalizacionM is not null) && tipo.RestriccionRuteo != RestriccionesRuteo.Penalizacion)
                    return Problem(400, "El factor y el radio solo se configuran en tipos que penalizan el ruteo.");
                if (body.FactorPenalizacion is < 1000) return Problem(400, "El factor de penalización va en milésimas y debe ser 1000 o más.");
                if (body.RadioPenalizacionM is <= 0 or > 5000) return Problem(400, "El radio de penalización debe ser de 1 a 5000 metros.");
                if (body.VigenciaPorDefectoHoras is <= 0 or > (int)IncidenteService.MaxVigenciaHoras) return Problem(400, "La vigencia por defecto debe ser de 1 a 8760 horas.");
                int? prioridad = null;
                var cambiarPrioridad = body.Prioridad.ValueKind != JsonValueKind.Undefined;
                if (cambiarPrioridad && body.Prioridad.ValueKind != JsonValueKind.Null)
                {
                    if (body.Prioridad.ValueKind != JsonValueKind.Number || !body.Prioridad.TryGetInt32(out var valor) || valor < 1)
                        return Problem(400, "La prioridad debe ser un entero de 1 a 2147483647 o null.");
                    prioridad = valor;
                }
                if (body.GeneraOrdenCuadrilla.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.True or JsonValueKind.False))
                    return Problem(400, "Indicá generaOrdenCuadrilla con true o false.");
                bool? generaOrden = body.GeneraOrdenCuadrilla.ValueKind == JsonValueKind.Undefined ? null : body.GeneraOrdenCuadrilla.GetBoolean();

                var cambio = new CambioTipoIncidente(body.FactorPenalizacion, body.RadioPenalizacionM, body.VigenciaPorDefectoHoras, cambiarPrioridad, prioridad, generaOrden);
                var resultado = await repositorio.ActualizarTipoAsync(id, cambio, time.GetUtcNow(), cancellationToken);
                if (resultado is null) return Problem(404, "El tipo de incidente no existe.");
                var actualizado = resultado.Tipo;
                if (resultado.Modificado)
                {
                    // D41: every change of a default duration stays recorded.
                    var detallePrioridad = cambiarPrioridad
                        ? $";prioridad:{actualizado.Prioridad?.ToString(CultureInfo.InvariantCulture) ?? "null"}"
                        : "";
                    // T74: the crew-order switch is recorded when the request sets it.
                    var detalleOrden = generaOrden is { } genera ? $";generaOrden:{(genera ? "true" : "false")}" : "";
                    audit.Record("AlertaTipoIncidenteActualizado", login: "cuenta:" + JwtTokenService.CuentaIdFromPrincipal(principal),
                        reason: $"tipo:{id};factor:{actualizado.FactorPenalizacion};radio:{actualizado.RadioPenalizacionM};vigenciaHoras:{actualizado.VigenciaPorDefectoHoras}{detallePrioridad}{detalleOrden}");
                }
                return Results.Ok(new { data = TipoDto(actualizado), meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        // ---- Tiempo real ----

        app.MapHub<OperacionHub>(OperacionHub.Ruta).RequireAuthorization(ApiAuthentication.AlertaEquipoPolicy);
        return app;
    }

    private static EntidadResponsable? Entidad(Incidente i, IReadOnlyDictionary<int, EntidadResponsable> entidades) =>
        i.IdEntidadDerivada is { } id ? entidades.GetValueOrDefault(id) : null;

    private static async Task<IResult> ConTipoAsync(IncidenteService servicio, ResultadoIncidente resultado, CancellationToken cancellationToken)
    {
        if (resultado.Estado != ResultadoAccion.Ok) return Resultado(resultado, (_, _) => new { });
        var tipos = await servicio.TiposAsync(cancellationToken);
        var entidades = await servicio.EntidadesAsync(cancellationToken);
        return Resultado(resultado, (i, r) => new
        {
            incidente = IncidenteDtos.Equipo(i, tipos.GetValueOrDefault(i.IdTipo), Entidad(i, entidades)),
            restricciones = r.Select(IncidenteDtos.Restriccion)
        });
    }

    private static (DatosEntidad? Datos, IResult? Problema) Entidad(EntidadRequest body)
    {
        var nombre = body.Nombre?.Trim();
        if (string.IsNullOrEmpty(nombre) || nombre.Length > 150) return (null, Problem(400, "Indicá el nombre de la entidad (hasta 150 caracteres)."));
        var url = string.IsNullOrWhiteSpace(body.CanalOficialUrl) ? null : body.CanalOficialUrl.Trim();
        if (url is not null && (url.Length > 500 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")))
            return (null, Problem(400, "El canal oficial debe ser una URL https:// o http:// completa."));
        var texto = string.IsNullOrWhiteSpace(body.CanalOficialTexto) ? null : body.CanalOficialTexto.Trim();
        if (texto is { Length: > 300 }) return (null, Problem(400, "El texto del canal oficial puede tener hasta 300 caracteres."));
        var fuente = string.IsNullOrWhiteSpace(body.FuenteVerificacion) ? null : body.FuenteVerificacion.Trim();
        if (fuente is { Length: > 500 }) return (null, Problem(400, "La fuente de verificación puede tener hasta 500 caracteres."));
        var verificado = body.Verificado == true;
        // P12: an entity counts as verified only with an official source.
        if (verificado && fuente is null) return (null, Problem(400, "Para marcar la entidad como verificada indicá la fuente oficial de verificación."));
        return (new DatosEntidad(nombre, url, texto, verificado, fuente, body.Activa ?? true), null);
    }

    private static object EntidadDto(EntidadResponsable e) => new
    {
        idEntidad = e.IdEntidad,
        nombre = e.Nombre,
        canalOficialUrl = e.CanalOficialUrl,
        canalOficialTexto = e.CanalOficialTexto,
        verificado = e.Verificado,
        fuenteVerificacion = e.FuenteVerificacion,
        activa = e.Activa
    };

    private static object TipoDto(TipoIncidente t) => new
    {
        idTipo = t.IdTipo,
        codigo = t.Codigo,
        categoria = t.Categoria,
        nombre = t.Nombre,
        restriccionRuteo = t.RestriccionRuteo,
        factorPenalizacion = t.FactorPenalizacion,
        radioPenalizacionM = t.RadioPenalizacionM,
        vigenciaPorDefectoHoras = t.VigenciaPorDefectoHoras,
        vigenciaHastaResolver = t.VigenciaHastaResolver,
        muestraAvisoSeguridad = t.MuestraAvisoSeguridad,
        prioridad = t.Prioridad,
        generaOrdenCuadrilla = t.GeneraOrdenCuadrilla
    };
}
