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
/// graph computes the route (OSRM did not answer, §5.2 step 4).
/// </summary>
public sealed record RutaRequest(PuntoRuta? Origen, PuntoRuta? Destino, JsonElement? Osrm, int? OsrmPrecision, string? Canal);

/// <summary>
/// Hybrid routing API (plan §5.2, §8; PT-16, PT-17, PT-63): <c>POST /api/rutas</c>, <c>GET /api/grafo/vigente</c>,
/// <c>GET /api/grafo/vigente/archivo</c> and <c>GET /api/restricciones/vigentes</c>.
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

    public static IServiceCollection AddAlertaRuteo(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(RuteoOptions.From(configuration));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IH3Indexer, NativeH3Indexer>();
        // SQL Server storage (scripts 11 and 12). Tests register in-memory implementations before calling this method.
        services.TryAddSingleton<IArchivoGrafoVigenteSource, SqlArchivoGrafoVigenteSource>();
        services.TryAddSingleton<IRestriccionRepository, SqlRestriccionRepository>();
        services.TryAddSingleton<IRutasSolicitadasRepository, SqlRutasSolicitadasRepository>();
        services.TryAddSingleton<GrafoVigenteService>();
        services.TryAddSingleton<RestriccionService>();
        services.AddHostedService<GrafoVigenteHostedService>();
        return services;
    }

    private static IResult Problem(int status, string detail) => Results.Problem(statusCode: status, title: status switch
    {
        400 => "Bad Request",
        503 => "Service Unavailable",
        _ => "Error"
    }, detail: detail);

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
            object data;
            if (osrm is not null && !CruceRestricciones.Cruza(osrm, estado.Restricciones.Where(r => r.VigenteEn(ahora)).Select(r => r.IdTramo), grafo.Geometria, options.ToleranciaMetros))
            {
                (motor, resultado) = (MotoresRuta.Osrm, ResultadosRuta.Ruta);
                data = new { motor, resultado, fechaInstantaneaOsm = fechaOsm, ruta = (object?)null };
            }
            else
            {
                RouteResult r;
                try
                {
                    using var restricciones = grafo.Grafo.Restrictions(estado.Restricciones.Select(x => x.ParaMotor()).ToList(), ahora.ToUnixTimeSeconds());
                    r = grafo.Grafo.RoutePoints(ACoord(request.Origen!), ACoord(request.Destino!), options.MaxAjusteCm, RoutingAlgorithm.AStar, restricciones);
                }
                catch (AlertaException exception)
                {
                    logger.LogError(exception, "AlertaRuta: el motor falló. Codigo={Codigo}", exception.Code);
                    return Problem(503, MotorFallo);
                }

                motor = MotoresRuta.Grafo;
                switch (r.Status)
                {
                    case RouteStatus.Ok:
                        resultado = ResultadosRuta.Ruta;
                        data = new { motor, resultado, fechaInstantaneaOsm = fechaOsm, ruta = RutaDto(r.Route!) };
                        break;
                    case RouteStatus.SinRuta:
                        resultado = ResultadosRuta.SinRuta;
                        data = new { motor, resultado, fechaInstantaneaOsm = fechaOsm, ruta = (object?)null };
                        break;
                    default:
                        resultado = ResultadosRuta.FueraDeRed;
                        data = new
                        {
                            motor,
                            resultado,
                            fechaInstantaneaOsm = fechaOsm,
                            ruta = (object?)null,
                            punto = r.Status == RouteStatus.OrigenFueraDeRed ? "origen" : "destino",
                            nearest_cm = r.NearestCm
                        };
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

            return Results.Ok(new { data, meta = new { } });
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
        }).RequireAuthorization(ApiAuthentication.AlertaEquipoPolicy);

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
        }).RequireAuthorization(ApiAuthentication.AlertaEquipoPolicy);

        app.MapGet("/api/restricciones/vigentes", async (string? desde, GrafoVigenteService grafos, IRestriccionRepository repositorio, TimeProvider time, ILogger<GrafoVigenteService> logger, CancellationToken cancellationToken) =>
        {
            var ahora = time.GetUtcNow();
            var instante = ahora;
            if (!string.IsNullOrWhiteSpace(desde) &&
                !DateTimeOffset.TryParse(desde, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out instante))
                return Problem(400, DesdeInvalido);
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
                    restricciones = lista.Select(r => new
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
        }).RequireAuthorization(ApiAuthentication.AlertaEquipoPolicy);

        return app;
    }
}
