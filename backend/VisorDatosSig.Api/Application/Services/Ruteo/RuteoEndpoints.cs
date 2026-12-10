using System.Globalization;
using System.Text.Json;
using AlertaCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Net.Http.Headers;

namespace VisorDatosSig.Api;

public sealed record PuntoRuta(double? Lat, double? Lon);

/// <summary>
/// Body of <c>POST /api/rutas</c>. <see cref="Osrm"/> is the geometry the client got from OSRM: an encoded polyline
/// (precision <see cref="OsrmPrecision"/>, 5 by default, 6 for <c>polyline6</c>) or a GeoJSON LineString; without it the
/// graph computes the route (OSRM did not answer, §5.2 step 4). When <see cref="PreferirGrafo"/> is true, the API runs
/// the road graph directly inside coverage and keeps <see cref="Osrm"/> as out-of-coverage fallback.
/// </summary>
public sealed record RutaRequest(PuntoRuta? Origen, PuntoRuta? Destino, JsonElement? Osrm, int? OsrmPrecision, string? Canal, bool? PreferirGrafo = null);

/// <summary>
/// GeoJSON of the segments of the loaded graph. The geometry comes from the loaded graph file itself
/// (<see cref="GrafoCargado.Geometria"/>, read by <see cref="GrafoGeometria"/>: nodes plus intermediate vertices of the
/// segment's first edge), not from <c>RedVialTramosVigentes</c>: it is always the snapshot routing uses, needs no
/// database round trip and works with the fixture graphs. <see cref="AlertaGraph"/> does not expose edge geometry.
/// </summary>
public static class TramosGeoJson
{
    public static object Linea(IReadOnlyList<Coord> coords) => new
    {
        type = "LineString",
        coordinates = (coords.Count == 1 ? new[] { coords[0], coords[0] } : coords).Select(c => new[] { c.LonE7 / 1e7, c.LatE7 / 1e7 })
    };

    public static object Feature(long idTramo, IReadOnlyList<Coord> coords) =>
        new { type = "Feature", id = idTramo, geometry = Linea(coords), properties = new { idTramo } };

    /// <summary>A FeatureCollection with the given segments that exist in the graph, in the given order.</summary>
    public static object Coleccion(GrafoCargado? grafo, IEnumerable<long> ids) => new
    {
        type = "FeatureCollection",
        features = grafo is null ? new List<object>() : ids.Where(grafo.Geometria.ContainsKey).Select(id => Feature(id, grafo.Geometria[id])).ToList()
    };

    internal static IEnumerable<object> FeaturesConMetadatos(GrafoCargado? grafo, IReadOnlyList<long> ids, IReadOnlyDictionary<long, TramoMetadatos>? metadatos)
    {
        if (grafo is null) yield break;
        foreach (var idTramo in ids)
        {
            var datos = metadatos?.GetValueOrDefault(idTramo);
            yield return new
            {
                type = "Feature",
                id = idTramo,
                geometry = Linea(grafo.Geometria[idTramo]),
                properties = new
                {
                    idTramo,
                    nombre = string.IsNullOrWhiteSpace(datos?.Nombre) ? null : datos.Nombre,
                    clase = datos?.Clase,
                    longitudM = datos?.LongitudM,
                    indiceSusceptibilidad = datos?.IndiceSusceptibilidad,
                    nivelSusceptibilidad = BusquedaTramos.Nivel(datos?.ClaseSusceptibilidad),
                    barrio = datos?.Barrio
                }
            };
        }
    }

    /// <summary><c>1,2,3</c> → distinct ids in order; null when empty or any entry is not an integer.</summary>
    public static IReadOnlyList<long>? LeerIds(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var ids = new List<long>();
        foreach (var parte in texto.Split(','))
        {
            if (!long.TryParse(parte.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var id)) return null;
            if (!ids.Contains(id)) ids.Add(id);
        }
        return ids;
    }
}

/// <summary>
/// Hybrid routing API (plan §5.2, §8; PT-16, PT-17, PT-63): <c>POST /api/rutas</c>, <c>GET /api/grafo/vigente</c>,
/// <c>GET /api/grafo/vigente/archivo</c>, <c>GET /api/restricciones/vigentes</c> and <c>GET /api/tramos</c>.
/// </summary>
public static class RuteoEndpoints
{
    internal const string SinGrafo = "El ruteo no está disponible: todavía no hay un grafo vial cargado. Volvé a intentar en unos minutos.";
    private const string PuntosInvalidos = "Indicá el origen y el destino con lat y lon.";
    private const string CanalInvalido = "Indicá el canal: App o Web.";
    private const string PrecisionInvalida = "osrmPrecision debe ser 5 o 6.";
    private const string OsrmInvalida = "La geometría de OSRM no es válida: mandá una polilínea codificada o un LineString GeoJSON.";
    private const string DesdeInvalido = "desde debe ser una fecha ISO 8601, por ejemplo 2026-12-09T12:00:00Z.";
    private const string RestriccionesNoDisponibles = "No se pudieron consultar las restricciones vigentes. Volvé a intentar en unos minutos.";
    private const string MotorFallo = "No se pudo calcular la ruta. Volvé a intentar en unos minutos.";
    /// <summary>S32, C8: detail of the 409 answered when a route that avoids every active block cannot be guaranteed.</summary>
    internal const string SinRutaSegura = "No pudimos calcular una ruta que evite las calles bloqueadas. Probá de nuevo en un momento.";
    /// <summary>S32, C8: <c>codigo</c> extension of that 409 problem.</summary>
    internal const string CodigoSinRutaSegura = "SinRutaSegura";
    private const string IdsInvalidos = "Indicá los tramos con ids=<IdTramo>,<IdTramo>,… (números enteros).";
    private const string BboxInvalido = "Indicá un bbox en grados WGS 84 (minLon,minLat,maxLon,maxLat), de hasta 0.05° por lado.";
    private const string AreaExcedida = "El área supera el límite de consulta. Reducí el bbox y volvé a intentar.";
    private const string AreaNoDisponible = "No se pudieron consultar los datos de los tramos del área. Volvé a intentar en unos minutos.";
    private const string GeometriaInvalida = "geometria debe ser 1 (con la geometría de cada tramo) o 0.";
    internal const string BusquedaCorta = "Escribí al menos 2 letras del nombre de la calle.";
    internal const string PuntoBusquedaInvalido = "Indicá lat y lon juntos, en grados (WGS 84).";
    private const string BusquedaNoDisponible = "La búsqueda de calles no está disponible. Volvé a intentar en unos minutos.";

    public static IServiceCollection AddAlertaRuteo(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(RuteoOptions.From(configuration));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IH3Indexer, NativeH3Indexer>();
        // SQL Server storage (scripts 11 and 12). Tests register in-memory implementations before calling this method.
        services.TryAddSingleton<IArchivoGrafoVigenteSource, SqlArchivoGrafoVigenteSource>();
        services.TryAddSingleton<IRestriccionRepository, SqlRestriccionRepository>();
        services.TryAddSingleton<IRutasSolicitadasRepository, SqlRutasSolicitadasRepository>();
        services.TryAddSingleton<ITramoBusquedaRepository, SqlTramoBusquedaRepository>();
        services.TryAddSingleton<ITramoMetadatosRepository, SqlTramoMetadatosRepository>();
        services.TryAddSingleton<IBarrioOsmRepository, SqlBarrioOsmRepository>();
        services.TryAddSingleton<GrafoVigenteService>();
        services.TryAddSingleton<RestriccionService>();
        services.AddHostedService<GrafoVigenteHostedService>();
        return services;
    }

    private static IResult Problem(int status, string detail) => Results.Problem(statusCode: status, title: status switch
    {
        400 => "Bad Request",
        409 => "Conflict",
        422 => "Unprocessable Entity",
        503 => "Service Unavailable",
        _ => "Error"
    }, detail: detail);

    private static IResult ProblemSinRutaSegura() => Results.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Conflict",
        detail: SinRutaSegura,
        extensions: new Dictionary<string, object?> { ["codigo"] = CodigoSinRutaSegura });

    private static DateTimeOffset FechaOsm(GrafoCargado grafo) => DateTimeOffset.FromUnixTimeSeconds(grafo.Grafo.Info.OsmSnapshotUnix);

    private static bool Valido(PuntoRuta? p) =>
        p is { Lat: { } lat, Lon: { } lon } && double.IsFinite(lat) && double.IsFinite(lon) && lat is >= -90 and <= 90 && lon is >= -180 and <= 180;

    private static Coord ACoord(PuntoRuta p) => new((int)Math.Round(p.Lat!.Value * 1e7), (int)Math.Round(p.Lon!.Value * 1e7));

    private static object RutaDto(AlertaCore.Route route)
    {
        var coords = route.Geometry.Select(c => new[] { c.LonE7 / 1e7, c.LatE7 / 1e7 }).ToList();
        if (coords.Count == 1) coords.Add(coords[0]); // a LineString needs two positions (origin and destination coincide)
        return new
        {
            geometria = new { type = "LineString", coordinates = coords },
            distanciaM = route.LengthCm / 100.0,
            duracionS = Math.Round(route.CostMs / 1000.0, 1),
            tramos = route.Traversed.Select(t => new { idTramo = t.SegmentId, desdeNodo = t.FromOsm, hastaNodo = t.ToOsm })
        };
    }

    public static IEndpointRouteBuilder MapAlertaRuteo(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/rutas", async (RutaRequest? request, GrafoVigenteService grafos, IRutasSolicitadasRepository rutas, IH3Indexer h3, RuteoOptions options, TimeProvider time, ILogger<GrafoVigenteService> logger, CancellationToken cancellationToken) =>
        {
            if (request is null || !Valido(request.Origen) || !Valido(request.Destino)) return Problem(400, PuntosInvalidos);
            var canal = CanalesRuta.Normalizar(request.Canal);
            if (canal is null) return Problem(400, CanalInvalido);
            var precision = request.OsrmPrecision ?? 5;
            if (precision is not (5 or 6)) return Problem(400, PrecisionInvalida);
            IReadOnlyList<(double Lat, double Lon)>? osrm = null;
            if (request.Osrm is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } geometria)
            {
                osrm = GeometriaOsrm.Leer(geometria, precision);
                if (osrm is null || osrm.Count < 2 || osrm.Any(p => !Valido(new PuntoRuta(p.Lat, p.Lon)))) return Problem(400, OsrmInvalida);
            }

            var estado = grafos.Estado;
            if (estado is null) return Problem(503, SinGrafo);
            var grafo = estado.Grafo;
            var ahora = time.GetUtcNow();
            var fechaOsm = FechaOsm(grafo);

            string motor, resultado;
            object? data;
            // S32, C8: an OSRM line is answered only when it crosses no active restriction of the loaded snapshot.
            bool OsrmSinCruces(IReadOnlyList<(double Lat, double Lon)> linea) =>
                !CruceRestricciones.Cruza(linea, estado.Restricciones.Where(r => r.VigenteEn(ahora)).Select(r => r.IdTramo), grafo.Geometria, options.ToleranciaMetros);
            var origenCoord = ACoord(request.Origen!);
            var destinoCoord = ACoord(request.Destino!);
            SnapResult snapOrigen, snapDestino;
            try
            {
                snapOrigen = grafo.Grafo.Snap(origenCoord, options.MaxAjusteCm);
                snapDestino = grafo.Grafo.Snap(destinoCoord, options.MaxAjusteCm);
            }
            catch (AlertaException exception)
            {
                logger.LogError(exception, "AlertaRuta: el motor falló. Codigo={Codigo}", exception.Code);
                return Problem(503, MotorFallo);
            }

            var fueraPunto = snapOrigen.Status != SnapStatus.Ok ? "origen"
                : snapDestino.Status != SnapStatus.Ok ? "destino"
                : null;
            var fueraNearestCm = snapOrigen.Status != SnapStatus.Ok ? snapOrigen.NearestCm
                : snapDestino.Status != SnapStatus.Ok ? snapDestino.NearestCm
                : null;

            if (fueraPunto is not null)
            {
                if (osrm is not null)
                {
                    ResultadoRuteoParcial parcial;
                    try
                    {
                        parcial = RuteoHibrido.CalcularParcial(
                            grafo,
                            (request.Origen!.Lat!.Value, request.Origen.Lon!.Value),
                            (request.Destino!.Lat!.Value, request.Destino.Lon!.Value),
                            snapOrigen.Status == SnapStatus.Ok,
                            snapDestino.Status == SnapStatus.Ok,
                            osrm,
                            estado.Restricciones,
                            ahora,
                            options.MaxAjusteCm);
                    }
                    catch (AlertaException exception)
                    {
                        logger.LogError(exception, "AlertaRuta: el motor falló en ruteo parcial. Codigo={Codigo}", exception.Code);
                        return Problem(503, MotorFallo);
                    }

                    switch (parcial.Estado)
                    {
                        case EstadoRuteoParcial.Cosida:
                            (motor, resultado) = (MotoresRuta.Grafo, ResultadosRuta.Ruta);
                            data = new
                            {
                                motor,
                                resultado,
                                fechaInstantaneaOsm = fechaOsm,
                                ruta = new
                                {
                                    geometria = new { type = "LineString", coordinates = parcial.Geometria.Select(p => new[] { p.Lon, p.Lat }).ToList() },
                                    distanciaM = parcial.DistanciaM,
                                    duracionS = parcial.DuracionS,
                                    tramos = parcial.Tramos.Select(t => new { idTramo = t.SegmentId, desdeNodo = t.FromOsm, hastaNodo = t.ToOsm })
                                },
                                sinCoberturaIncidentes = true,
                                coberturaParcial = true,
                                punto = fueraPunto,
                                nearest_cm = fueraNearestCm
                            };
                            break;
                        case EstadoRuteoParcial.SinRuta:
                            (motor, resultado) = (MotoresRuta.Grafo, ResultadosRuta.SinRuta);
                            data = new
                            {
                                motor,
                                resultado,
                                fechaInstantaneaOsm = fechaOsm,
                                ruta = (object?)null,
                                sinCoberturaIncidentes = true,
                                coberturaParcial = true,
                                punto = fueraPunto,
                                nearest_cm = fueraNearestCm
                            };
                            break;
                        case EstadoRuteoParcial.SoloOsrm when OsrmSinCruces(osrm):
                            // No in-network part could be routed, but the OSRM line itself crosses no active restriction.
                            (motor, resultado) = (MotoresRuta.Osrm, ResultadosRuta.Ruta);
                            data = new
                            {
                                motor,
                                resultado,
                                fechaInstantaneaOsm = fechaOsm,
                                ruta = (object?)null,
                                sinCoberturaIncidentes = true,
                                coberturaParcial = false,
                                punto = fueraPunto,
                                nearest_cm = fueraNearestCm
                            };
                            break;
                        default:
                            // SoloOsrm over a block, or an OSRM leg of the stitch runs over a block (Insegura).
                            (motor, resultado, data) = (MotoresRuta.Grafo, ResultadosRuta.SinRutaSegura, null);
                            break;
                    }
                }
                else
                {
                    (motor, resultado) = (MotoresRuta.Grafo, ResultadosRuta.FueraDeRed);
                    data = new
                    {
                        motor,
                        resultado,
                        fechaInstantaneaOsm = fechaOsm,
                        ruta = (object?)null,
                        sinCoberturaIncidentes = true,
                        punto = fueraPunto,
                        nearest_cm = fueraNearestCm
                    };
                }
            }
            else if (osrm is not null && request.PreferirGrafo != true && OsrmSinCruces(osrm))
            {
                (motor, resultado) = (MotoresRuta.Osrm, ResultadosRuta.Ruta);
                data = new { motor, resultado, fechaInstantaneaOsm = fechaOsm, ruta = (object?)null, sinCoberturaIncidentes = false };
            }
            else
            {
                RouteResult r;
                try
                {
                    using var restricciones = grafo.Grafo.Restrictions(estado.Restricciones.Select(x => x.ParaMotor()).ToList(), ahora.ToUnixTimeSeconds());
                    r = grafo.Grafo.RoutePoints(origenCoord, destinoCoord, options.MaxAjusteCm, RoutingAlgorithm.AStar, restricciones);
                }
                catch (AlertaException exception)
                {
                    logger.LogError(exception, "AlertaRuta: el motor falló. Codigo={Codigo}", exception.Code);
                    return Problem(503, MotorFallo);
                }

                switch (r.Status)
                {
                    case RouteStatus.Ok:
                        (motor, resultado) = (MotoresRuta.Grafo, ResultadosRuta.Ruta);
                        data = new { motor, resultado, fechaInstantaneaOsm = fechaOsm, ruta = RutaDto(r.Route!), sinCoberturaIncidentes = false };
                        break;
                    case RouteStatus.SinRuta:
                        (motor, resultado) = (MotoresRuta.Grafo, ResultadosRuta.SinRuta);
                        data = new { motor, resultado, fechaInstantaneaOsm = fechaOsm, ruta = (object?)null, sinCoberturaIncidentes = false };
                        break;
                    default:
                        var punto = r.Status == RouteStatus.OrigenFueraDeRed ? "origen" : "destino";
                        if (osrm is not null && !OsrmSinCruces(osrm))
                        {
                            (motor, resultado, data) = (MotoresRuta.Grafo, ResultadosRuta.SinRutaSegura, null);
                        }
                        else if (osrm is not null)
                        {
                            (motor, resultado) = (MotoresRuta.Osrm, ResultadosRuta.Ruta);
                            data = new
                            {
                                motor,
                                resultado,
                                fechaInstantaneaOsm = fechaOsm,
                                ruta = (object?)null,
                                sinCoberturaIncidentes = true,
                                punto,
                                nearest_cm = r.NearestCm
                            };
                        }
                        else
                        {
                            (motor, resultado) = (MotoresRuta.Grafo, ResultadosRuta.FueraDeRed);
                            data = new
                            {
                                motor,
                                resultado,
                                fechaInstantaneaOsm = fechaOsm,
                                ruta = (object?)null,
                                sinCoberturaIncidentes = true,
                                punto,
                                nearest_cm = r.NearestCm
                            };
                        }
                        break;
                }
            }

            // D37: operational metrics only — no account, no coordinates; the origin as an H3 resolution-7 cell.
            var celda = h3.Cell(request.Origen!.Lat!.Value, request.Origen.Lon!.Value, RuteoOptions.CeldaH3Resolucion);
            try
            {
                await rutas.RegistrarAsync(new RutaSolicitada(ahora, canal, motor, resultado, celda is { } c ? unchecked((long)c) : null), cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "AlertaRuta: no se pudo registrar la ruta solicitada (métrica). Motor={Motor} Resultado={Resultado}", motor, resultado);
            }

            return data is null ? ProblemSinRutaSegura() : Results.Ok(new { data, meta = new { } });
        }).RequireAuthorization(ApiAuthentication.AlertaCuentaPolicy).RequireRateLimiting(AccountRateLimits.PorCuenta);

        app.MapGet("/api/grafo/vigente", (GrafoVigenteService grafos) =>
        {
            if (grafos.Estado is not { } estado) return Problem(503, SinGrafo);
            var g = estado.Grafo;
            return Results.Ok(new
            {
                data = new
                {
                    idArchivoGrafo = g.Archivo.IdArchivoGrafo,
                    idInstantanea = g.Archivo.IdInstantanea,
                    versionFormato = g.Archivo.VersionFormato,
                    versionMotor = g.Archivo.VersionMotor,
                    sha256 = g.Archivo.Suma.ToLowerInvariant(),
                    tamanoBytes = g.Bytes.Length,
                    fechaInstantaneaOsm = FechaOsm(g),
                    fechaGeneracion = g.Archivo.FechaGeneracion
                },
                meta = new { }
            });
        }).RequireAuthorization(ApiAuthentication.AlertaCuentaPolicy); // S32, C8: offline copy for every account

        app.MapGet("/api/grafo/vigente/archivo", (GrafoVigenteService grafos, HttpContext context) =>
        {
            if (grafos.Estado is not { } estado) return Problem(503, SinGrafo);
            var g = estado.Grafo;
            // Clients (WASM, Android) revalidate with If-None-Match; the ETag is the SHA-256 of ArchivosGrafo.
            context.Response.Headers.CacheControl = "private, no-cache";
            return Results.Bytes(
                g.Bytes,
                "application/octet-stream",
                fileDownloadName: Path.GetFileName(g.Archivo.Ruta.Replace('\\', '/')),
                entityTag: new EntityTagHeaderValue("\"" + g.Archivo.Suma.ToLowerInvariant() + "\""));
        }).RequireAuthorization(ApiAuthentication.AlertaCuentaPolicy).RequireRateLimiting(AccountRateLimits.PorCuenta);

        app.MapGet("/api/tramos", async (string? ids, GrafoVigenteService grafos, RuteoOptions options, ITramoMetadatosRepository repositorio, ILogger<GrafoVigenteService> logger, CancellationToken cancellationToken) =>
        {
            var lista = TramosGeoJson.LeerIds(ids);
            if (lista is null) return Problem(400, IdsInvalidos);
            if (lista.Count > options.MaxTramosPorConsulta) return Problem(400, $"Pedí hasta {options.MaxTramosPorConsulta} tramos por consulta.");
            if (grafos.Estado is not { } estado) return Problem(503, SinGrafo);
            var grafo = estado.Grafo;
            var conocidos = lista.Where(grafo.Geometria.ContainsKey).ToArray();
            var metadatos = await TramosMetadatos.LeerOpcionalesAsync(repositorio, grafo, conocidos, logger, cancellationToken);
            return Results.Ok(new
            {
                data = new
                {
                    type = "FeatureCollection",
                    idInstantanea = grafo.Archivo.IdInstantanea,
                    features = TramosGeoJson.FeaturesConMetadatos(grafo, conocidos, metadatos),
                    desconocidos = lista.Where(id => !grafo.Geometria.ContainsKey(id))
                },
                meta = new { }
            });
        }).RequireAuthorization(ApiAuthentication.AlertaEquipoPolicy);

        app.MapGet("/api/tramos/area", async (HttpRequest request, GrafoVigenteService grafos, RuteoOptions options, ITramoMetadatosRepository repositorio, ILogger<GrafoVigenteService> logger, CancellationToken cancellationToken) =>
        {
            var valores = request.Query["bbox"];
            if (valores.Count != 1 || valores[0] is not { Length: <= TramosArea.MaxTexto } texto || Bbox.Parse(texto) is not { } bbox ||
                bbox.MaxLon > bbox.MinLon + TramosArea.MaxLado || bbox.MaxLat > bbox.MinLat + TramosArea.MaxLado)
                return Problem(400, BboxInvalido);
            if (grafos.Estado is not { } estado) return Problem(503, SinGrafo);
            var grafo = estado.Grafo;
            var idsArea = grafo.Area.Buscar(bbox, options.MaxTramosPorConsulta, cancellationToken);
            if (idsArea is null) return Problem(422, AreaExcedida);

            IReadOnlyDictionary<long, TramoMetadatos>? metadatos = null;
            try
            {
                if (idsArea.Count != 0) metadatos = await repositorio.LeerAsync(grafo.Archivo, idsArea, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "AlertaTramos: falló la consulta de datos de los tramos del área.");
                return Problem(503, AreaNoDisponible);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return Results.Ok(new
            {
                data = new
                {
                    type = "FeatureCollection",
                    idInstantanea = grafo.Archivo.IdInstantanea,
                    idArchivoGrafo = grafo.Archivo.IdArchivoGrafo,
                    features = TramosGeoJson.FeaturesConMetadatos(grafo, idsArea, metadatos)
                },
                meta = new { completo = true }
            });
        }).RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        // S30 C2: segments of the loaded graph by street name (every word, accent-insensitive), closest first.
        app.MapGet("/api/tramos/buscar", async (string? q, string? lat, string? lon, int? limite, GrafoVigenteService grafos, ITramoBusquedaRepository busqueda, ILogger<GrafoVigenteService> logger, CancellationToken cancellationToken) =>
        {
            if ((q?.Trim().Length ?? 0) < BusquedaTramos.MinCaracteres) return Problem(400, BusquedaCorta);
            var palabras = BusquedaTramos.Palabras(q);
            double? latitud = null, longitud = null;
            if (!string.IsNullOrWhiteSpace(lat) || !string.IsNullOrWhiteSpace(lon))
            {
                if (!double.TryParse(lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var la) || !double.TryParse(lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var lo) ||
                    !Valido(new PuntoRuta(la, lo)))
                    return Problem(400, PuntoBusquedaInvalido);
                (latitud, longitud) = (la, lo);
            }
            if (grafos.Estado is not { } estado) return Problem(503, SinGrafo);
            var grafo = estado.Grafo;
            IReadOnlyList<TramoEncontrado> encontrados;
            try
            {
                encontrados = await busqueda.BuscarAsync(new ConsultaTramos(grafo.Archivo.IdInstantanea, palabras, latitud, longitud, BusquedaTramos.Limite(limite)), cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "AlertaTramos: falló la búsqueda de calles.");
                return Problem(503, BusquedaNoDisponible);
            }

            return Results.Ok(new
            {
                data = new
                {
                    // Only segments of the loaded graph: the geometry is the one routing uses.
                    items = encontrados.Where(t => grafo.Geometria.ContainsKey(t.IdTramo)).Select(t => new
                    {
                        idTramo = t.IdTramo,
                        nombre = t.Nombre,
                        clase = t.Clase,
                        longitudM = t.LongitudM,
                        distanciaM = t.DistanciaM is { } d ? Math.Round(d, 1) : (double?)null,
                        geometria = TramosGeoJson.Linea(grafo.Geometria[t.IdTramo]),
                        nivelSusceptibilidad = BusquedaTramos.Nivel(t.ClaseSusceptibilidad),
                        indiceSusceptibilidad = t.IndiceSusceptibilidad,
                        barrio = t.Barrio
                    })
                },
                meta = new { }
            });
        }).RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapGet("/api/restricciones/vigentes", async (string? desde, string? geometria, GrafoVigenteService grafos, IRestriccionRepository repositorio, TimeProvider time, ILogger<GrafoVigenteService> logger, CancellationToken cancellationToken) =>
        {
            var ahora = time.GetUtcNow();
            var instante = ahora;
            if (!string.IsNullOrWhiteSpace(desde) &&
                !DateTimeOffset.TryParse(desde, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out instante))
                return Problem(400, DesdeInvalido);
            bool conGeometria;
            switch (geometria?.Trim().ToLowerInvariant())
            {
                case null or "" or "0" or "false": conGeometria = false; break;
                case "1" or "true": conGeometria = true; break;
                default: return Problem(400, GeometriaInvalida);
            }
            if (grafos.Estado is not { } estado) return Problem(503, SinGrafo);
            IReadOnlyList<RestriccionTramo> lista;
            try
            {
                lista = await repositorio.ListarActivasAsync(estado.Grafo.Archivo.IdInstantanea, instante, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "AlertaRestricciones: no se pudieron leer las restricciones vigentes.");
                return Problem(503, RestriccionesNoDisponibles);
            }

            return Results.Ok(new
            {
                data = new
                {
                    idArchivoGrafo = estado.Grafo.Archivo.IdArchivoGrafo,
                    idInstantanea = estado.Grafo.Archivo.IdInstantanea,
                    sha256 = estado.Grafo.Archivo.Suma.ToLowerInvariant(),
                    desde = instante,
                    generadoEn = ahora,
                    restricciones = lista.Select(r => conGeometria
                        ? (object)new
                        {
                            idTramo = r.IdTramo,
                            tipo = r.Tipo.ToString(),
                            factor = r.Tipo == RestrictionKind.Penalizacion ? (int?)r.Factor : null,
                            desde = r.Desde,
                            hasta = r.Hasta,
                            geometria = estado.Grafo.Geometria.TryGetValue(r.IdTramo, out var coords) ? TramosGeoJson.Linea(coords) : null
                        }
                        : new
                        {
                            idTramo = r.IdTramo,
                            tipo = r.Tipo.ToString(),
                            factor = r.Tipo == RestrictionKind.Penalizacion ? (int?)r.Factor : null,
                            desde = r.Desde,
                            hasta = r.Hasta
                        })
                },
                meta = new { }
            });
            // S32, C8: any signed-in account; each item is only segment, type, factor and validity (no incident, no
            // reporter, no validator), so nothing personal reaches citizens.
        }).RequireAuthorization(ApiAuthentication.AlertaCuentaPolicy); // S32: no rate limit; the Sala reloads it on every operations event

        return app;
    }
}
