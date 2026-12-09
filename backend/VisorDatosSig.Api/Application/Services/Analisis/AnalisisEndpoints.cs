using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using AlertaCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VisorDatosSig.Api;

public sealed record TramoEscenarioRequest(long? IdTramo, string? Tipo, int? Factor, DateTimeOffset? Desde, DateTimeOffset? Hasta);
public sealed record EscenarioRequest(string? Nombre, DateTimeOffset? Instante, TramoEscenarioRequest[]? Tramos);

/// <summary>H3 cell geometry (center and polygon) from alerta-core, cached per cell.</summary>
public static class GeometriaHex
{
    private static readonly ConcurrentDictionary<ulong, (double Lat, double Lon, double[][] Anillo)> Cache = new();

    public static string Id(long idHex) => unchecked((ulong)idHex).ToString("x", CultureInfo.InvariantCulture);

    public static (double Lat, double Lon, double[][] Anillo) De(long idHex) => Cache.GetOrAdd(unchecked((ulong)idHex), cell =>
    {
        var (centro, vertices) = AlertaH3.CellBoundary(cell);
        var anillo = vertices.Append(vertices[0]).Select(v => new[] { v.LonE7 / 1e7, v.LatE7 / 1e7 }).ToArray();
        return (centro.LatE7 / 1e7, centro.LonE7 / 1e7, anillo);
    });

    public static object Poligono(long idHex) => new { type = "Polygon", coordinates = new[] { De(idHex).Anillo } };

    public static bool EnCaja(long idHex, Bbox? caja)
    {
        if (caja is null) return true;
        var (lat, lon, _) = De(idHex);
        return caja.Contiene(lat, lon);
    }
}

/// <summary>
/// Spatial analysis API (plan Etapa 9, §8; T25): public services and accessibility (D8), accessibility by scenario,
/// saved Mesa scenarios, Gi* concentration of reports and flood susceptibility per segment. See <c>backend/docs/analisis.md</c>.
/// </summary>
public static class AnalisisEndpoints
{
    private const string NoDisponible = "El análisis no está disponible. Volvé a intentar en unos minutos.";
    private const string ServicioInvalido = "Indicá el servicio: Hospital o Bomberos.";
    private const string BboxInvalido = "bbox debe ser minLon,minLat,maxLon,maxLat en grados (WGS 84).";
    private const string BboxRequerido = "Indicá el área con bbox=minLon,minLat,maxLon,maxLat (WGS 84).";
    private const string EscenarioInvalido = "escenario debe ser Base, Actual o el número de un escenario guardado.";
    private const string EscenarioNoEncontrado = "El escenario no existe.";
    private const string TramosRequeridos = "Indicá los tramos del escenario: [{ idTramo, tipo: Bloqueo | Penalizacion, factor }].";
    private const string TipoTramoInvalido = "Cada tramo necesita idTramo y tipo Bloqueo o Penalizacion.";
    private const string FactorInvalido = "Una penalización necesita un factor en milésimas mayor o igual a 1000 (2000 = el doble de tiempo); un bloqueo no lleva factor.";
    private const string VigenciaInvalida = "La vigencia de un tramo debe terminar después de empezar.";
    private const string NombreLargo = "El nombre puede tener hasta 120 caracteres.";
    private const string VentanaInvalida = "Indicá la ventana con desde y hasta en ISO 8601 (desde < hasta), por ejemplo desde=2026-11-01T00:00:00Z.";
    private const string CategoriaInvalida = "Categoría no válida. Usá AguaDrenaje, TransitoVias, ServiciosLimpieza o Riesgo.";
    private const string TipoInvalido = "tipo debe ser el número de un tipo de incidente (IdTipo).";
    private const string FuenteRed = "© colaboradores de OpenStreetMap (ODbL); grafo vial de alerta-build";
    private const string AvisoConcentracion =
        "Zonas donde los reportes se agrupan más (Alta) o menos (Baja) de lo esperable si se repartieran al azar entre las celdas del área " +
        "(Getis-Ord Gi*). Muestran dónde se concentran los reportes; no indican causa ni explican por qué ocurren.";
    private const string NotaSusceptibilidad =
        "Índice de susceptibilidad a anegamiento por tramo (evaluación multicriterio AHP, relativo a esta ciudad): " +
        "señala los tramos que reúnen más factores asociados al anegamiento; no anticipa si un tramo se va a anegar.";

    public static IServiceCollection AddAlertaAnalisis(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(AnalisisOptions.From(configuration));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<AuthAuditService>();
        // SQL Server storage (scripts 11, 14 and 18). Tests register in-memory implementations before calling this method.
        services.TryAddSingleton<IServiciosRepository, SqlServiciosRepository>();
        services.TryAddSingleton<IHexagonosRepository, SqlHexagonosRepository>();
        services.TryAddSingleton<ISusceptibilidadRepository, SqlSusceptibilidadRepository>();
        services.TryAddSingleton<IConteoReportesSource, SqlConteoReportesSource>();
        services.TryAddSingleton<IEscenarioRepository, SqlEscenarioRepository>();
        services.TryAddSingleton<DatosAnalisis>();
        services.TryAddSingleton<AccesibilidadService>();
        return services;
    }

    private static IResult Problem(int status, string detail) =>
        Results.Problem(statusCode: status, title: status switch
        {
            400 => "Bad Request", 404 => "Not Found", 503 => "Service Unavailable",
            _ => ((HttpStatusCode)status).ToString()
        }, detail: detail);

    /// <summary>Storage or engine failures become a fixed 503 (the detail only goes to the log).</summary>
    private static async Task<IResult> Seguro(ILogger logger, string operacion, Func<Task<IResult>> handler)
    {
        try
        {
            return await handler();
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not BadHttpRequestException and not JsonException)
        {
            logger.LogError(exception, "AlertaAnalisis: falló {Operacion}.", operacion);
            return Problem(503, NoDisponible);
        }
    }

    private static bool LeerCaja(string? bbox, out Bbox? caja)
    {
        caja = null;
        if (string.IsNullOrWhiteSpace(bbox)) return true;
        caja = Bbox.Parse(bbox);
        return caja is not null;
    }

    private static object Feature(ResultadoCelda celda, ResultadoCelda? baseCelda, bool conBase, IReadOnlyDictionary<long, PoblacionHex> poblacion) => new
    {
        type = "Feature",
        id = GeometriaHex.Id(celda.IdHex),
        geometry = GeometriaHex.Poligono(celda.IdHex),
        properties = new
        {
            idHex = GeometriaHex.Id(celda.IdHex),
            costoMs = celda.CostoMs,
            minutos = celda.Minutos,
            costoMsBase = conBase ? baseCelda?.CostoMs : null,
            minutosBase = conBase ? baseCelda?.Minutos : null,
            diferenciaMinutos = conBase && celda.Minutos is { } m && baseCelda?.Minutos is { } b ? m - b : (int?)null,
            poblacion = poblacion.TryGetValue(celda.IdHex, out var p) ? p.Poblacion : (decimal?)null
        }
    };

    private static object Hexagonos(IReadOnlyList<ResultadoCelda> celdas, IReadOnlyList<ResultadoCelda>? baseCeldas, IReadOnlyDictionary<long, PoblacionHex> poblacion, Bbox? caja)
    {
        var porCelda = baseCeldas?.ToDictionary(c => c.IdHex);
        return new
        {
            type = "FeatureCollection",
            features = celdas.Where(c => GeometriaHex.EnCaja(c.IdHex, caja))
                .Select(c => Feature(c, porCelda?.GetValueOrDefault(c.IdHex), porCelda is not null, poblacion)).ToList()
        };
    }

    /// <summary>Population above the configured threshold over the whole area (not only the bbox).</summary>
    private static object Umbral(IReadOnlyList<ResultadoCelda> celdas, IReadOnlyDictionary<long, PoblacionHex> poblacion, AnalisisOptions options)
    {
        if (options.UmbralMinutos is null)
            return new
            {
                minutos = (double?)null, justificacion = (string?)null, poblacionSobreUmbral = (decimal?)null, poblacionSinRuta = (decimal?)null, poblacionSinDato = (decimal?)null,
                nota = "No hay un umbral configurado (Analisis__UmbralMinutos con su Analisis__UmbralJustificacion): el indicador de población queda vacío; no se usa un valor inventado."
            };
        if (!options.UmbralVigente)
            return new
            {
                minutos = (double?)null, justificacion = (string?)null, poblacionSobreUmbral = (decimal?)null, poblacionSinRuta = (decimal?)null, poblacionSinDato = (decimal?)null,
                nota = "Analisis__UmbralMinutos está configurado sin Analisis__UmbralJustificacion: no se aplica un umbral sin justificar."
            };
        if (poblacion.Count == 0)
            return new
            {
                minutos = options.UmbralMinutos, justificacion = options.UmbralJustificacion, poblacionSobreUmbral = (decimal?)null, poblacionSinRuta = (decimal?)null, poblacionSinDato = (decimal?)null,
                nota = "Falta cargar la población por hexágono (dbo.Hexagonos): el indicador queda vacío."
            };
        var umbral = options.UmbralMinutos.Value;
        var enResultado = celdas.ToDictionary(c => c.IdHex);
        decimal sobre = 0, sinRuta = 0, sinDato = 0;
        foreach (var (id, p) in poblacion)
        {
            if (!enResultado.TryGetValue(id, out var c)) sinDato += p.Poblacion;
            else if (c.Minutos is not { } m) sinRuta += p.Poblacion;
            else if (m > umbral) sobre += p.Poblacion;
        }
        return new
        {
            minutos = options.UmbralMinutos, justificacion = options.UmbralJustificacion,
            poblacionSobreUmbral = sobre, poblacionSinRuta = sinRuta, poblacionSinDato = sinDato,
            nota = string.Create(CultureInfo.InvariantCulture,
                $"Población de los hexágonos a más de {umbral} minutos del servicio más cercano, en toda el área. Aparte: sin ruta (ningún servicio alcanzable) y sin dato (hexágonos sin nodos de la red vial).")
        };
    }

    private static object Fuentes(IReadOnlyList<ServicioEmergencia> servicios, string servicio, GrafoCargado grafo, IReadOnlyDictionary<long, PoblacionHex> poblacion, object restricciones)
    {
        var deTipo = servicios.Where(s => s.Tipo == servicio).ToList();
        var pob = poblacion.Values.FirstOrDefault();
        return new
        {
            servicios = new { fuente = FuenteServicios(deTipo), fecha = deTipo.Max(s => s.FechaFuente) },
            red = new
            {
                fuente = FuenteRed,
                fecha = DateTimeOffset.FromUnixTimeSeconds(grafo.Grafo.Info.OsmSnapshotUnix),
                idArchivoGrafo = grafo.Archivo.IdArchivoGrafo,
                sha256 = grafo.Archivo.Suma.ToLowerInvariant()
            },
            poblacion = pob is null ? null : new { fuente = pob.Fuente, fecha = poblacion.Values.Max(p => p.FechaFuente) },
            restricciones
        };
    }

    private static string? FuenteServicios(IEnumerable<ServicioEmergencia> servicios)
    {
        var fuentes = servicios.Select(s => s.Fuente).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct().ToList();
        return fuentes.Count == 0 ? null : string.Join("; ", fuentes);
    }

    private static object Resumen(ResultadoServicio r) => new
    {
        celdas = r.Celdas.Count,
        celdasSinRuta = r.Celdas.Count(c => c.CostoMs is null),
        serviciosEnRed = r.ServiciosEnRed,
        serviciosFueraDeRed = r.ServiciosFueraDeRed.Count,
        idsServiciosFueraDeRed = r.ServiciosFueraDeRed
    };

    private static object RestriccionesDe(ResultadoAccesibilidad r) => r.Escenario switch
    {
        AccesibilidadService.Base => new { fuente = "Sin restricciones: escenario base de la red.", cantidad = 0, instante = (DateTimeOffset?)null },
        AccesibilidadService.Actual => new { fuente = "Bloqueos y penalizaciones vigentes de los incidentes validados (restricciones de ruteo, D29 y D39).", cantidad = r.Restricciones, instante = (DateTimeOffset?)r.Instante },
        _ => new { fuente = "Tramos del escenario simulado de la Mesa de escenarios.", cantidad = r.Restricciones, instante = (DateTimeOffset?)r.Instante }
    };

    private static object Calculo(ResultadoAccesibilidad r) => new { ms = r.Ms, enCache = r.EnCache, calculadoEn = r.CalculadoEn };

    private static object Respuesta(ResultadoAccesibilidad r, ResultadoAccesibilidad? baseR, string servicio, Bbox? caja, IReadOnlyDictionary<long, PoblacionHex> poblacion, AnalisisOptions options)
    {
        var celdas = r.PorTipo[servicio].Celdas;
        return new
        {
            escenario = r.Escenario,
            idEscenario = (int?)null,
            servicio,
            instante = r.Instante,
            hexagonos = Hexagonos(celdas, baseR?.PorTipo[servicio].Celdas, poblacion, caja),
            resumen = Resumen(r.PorTipo[servicio]),
            umbral = Umbral(celdas, poblacion, options),
            fuentes = Fuentes(r.Servicios, servicio, r.Grafo, poblacion, RestriccionesDe(r)),
            calculo = Calculo(r)
        };
    }

    private static object EscenarioDto(EscenarioGuardado e) => new
    {
        id = e.IdEscenario,
        tipo = e.Tipo,
        nombre = e.Nombre,
        fecha = e.Fecha,
        instante = e.Instante,
        grafo = new { idArchivoGrafo = e.IdArchivoGrafo, idInstantanea = e.IdInstantanea, sha256 = e.SumaGrafo },
        sumaServicios = e.SumaServicios,
        maxAjusteM = e.MaxAjusteM,
        tramos = e.Tramos.Select(TramoDto),
        calculoMs = e.DuracionCalculoMs
    };

    private static object TramoDto(TramoEscenario t) => new
    {
        idTramo = t.IdTramo,
        tipo = t.Tipo.ToString(),
        factor = t.Tipo == RestrictionKind.Penalizacion ? (int?)t.Factor : null,
        desde = t.Desde,
        hasta = t.Hasta
    };

    /// <summary>Validates the Mesa's segments; returns the error detail or the parsed segments.</summary>
    private static (string? Error, List<TramoEscenario> Tramos) LeerTramos(TramoEscenarioRequest[]? tramos, GrafoCargado grafo, int maximo)
    {
        if (tramos is null) return (TramosRequeridos, []);
        if (tramos.Length > maximo) return ($"Un escenario admite hasta {maximo} tramos.", []);
        var lista = new List<TramoEscenario>();
        foreach (var t in tramos)
        {
            if (t?.IdTramo is not { } id) return (TipoTramoInvalido, []);
            RestrictionKind tipo;
            if (string.Equals(t.Tipo?.Trim(), "Bloqueo", StringComparison.OrdinalIgnoreCase)) tipo = RestrictionKind.Bloqueo;
            else if (string.Equals(t.Tipo?.Trim(), "Penalizacion", StringComparison.OrdinalIgnoreCase)) tipo = RestrictionKind.Penalizacion;
            else return (TipoTramoInvalido, []);
            if (tipo == RestrictionKind.Penalizacion ? t.Factor is not >= 1000 : t.Factor is not null) return (FactorInvalido, []);
            if (t.Desde is { } d && t.Hasta is { } h && h <= d) return (VigenciaInvalida, []);
            lista.Add(new TramoEscenario(id, tipo, tipo == RestrictionKind.Penalizacion ? (uint)t.Factor!.Value : null, t.Desde, t.Hasta));
        }
        var desconocidos = lista.Select(t => t.IdTramo).Where(id => !grafo.Geometria.ContainsKey(id)).Distinct().ToList();
        if (desconocidos.Count > 0)
            return ("Estos tramos no existen en el grafo vigente: " + string.Join(", ", desconocidos.Select(x => x.ToString(CultureInfo.InvariantCulture))) + ".", []);
        return (null, lista);
    }

    private static bool LeerFecha(string? texto, out DateTimeOffset valor) =>
        DateTimeOffset.TryParse(texto, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out valor);

    public static IEndpointRouteBuilder MapAlertaAnalisis(this IEndpointRouteBuilder app)
    {
        // ---- Público (D8) ----

        app.MapGet("/api/public/servicios", (DatosAnalisis datos, ILogger<AccesibilidadService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la lista de servicios", async () =>
            {
                var servicios = await datos.ServiciosAsync(cancellationToken);
                return Results.Ok(new
                {
                    data = new
                    {
                        items = servicios.Select(s => new
                        {
                            id = s.IdServicio.ToString(CultureInfo.InvariantCulture),
                            tipo = s.Tipo,
                            nombre = s.Nombre,
                            lat = s.Lat,
                            lon = s.Lon,
                            fuente = s.Fuente,
                            fecha = s.FechaFuente,
                            osm = s.OsmTipo + s.OsmId.ToString(CultureInfo.InvariantCulture)
                        }),
                        fuente = FuenteServicios(servicios),
                        fecha = servicios.Max(s => s.FechaFuente),
                        nota = servicios.Count == 0
                            ? "Todavía no hay hospitales ni bomberos cargados: el equipo los carga desde OpenStreetMap con `alerta-build servicios --load-db` (ver backend/docs/analisis.md). No se muestran ubicaciones inventadas."
                            : null
                    },
                    meta = new { }
                });
            }))
            .RequireRateLimiting(AccountRateLimits.PublicoPorIp);

        app.MapGet("/api/public/accesibilidad", (string? bbox, string? servicio, AccesibilidadService accesibilidad, DatosAnalisis datos, AnalisisOptions options, ILogger<AccesibilidadService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la accesibilidad pública", async () =>
            {
                var tipo = TiposServicio.Normalizar(servicio);
                if (tipo is null) return Problem(400, ServicioInvalido);
                if (!LeerCaja(bbox, out var caja)) return Problem(400, BboxInvalido);
                var baseR = await accesibilidad.BaseAsync(cancellationToken);
                var actual = await accesibilidad.ActualAsync(cancellationToken);
                if (baseR is null || actual is null) return Problem(503, RuteoEndpoints.SinGrafo);
                var poblacion = await datos.PoblacionAsync(cancellationToken);
                return Results.Ok(new { data = Respuesta(actual, baseR, tipo, caja, poblacion, options), meta = new { } });
            }))
            .RequireRateLimiting(AccountRateLimits.PublicoPorIp);

        // ---- Equipo: Validador o Administrador (plan §8) ----

        app.MapGet("/api/analisis/accesibilidad", (string? escenario, string? servicio, string? bbox, AccesibilidadService accesibilidad, DatosAnalisis datos, IEscenarioRepository escenarios, GrafoVigenteService grafos, AnalisisOptions options, ILogger<AccesibilidadService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la accesibilidad por escenario", async () =>
            {
                var tipo = TiposServicio.Normalizar(servicio);
                if (tipo is null) return Problem(400, ServicioInvalido);
                if (!LeerCaja(bbox, out var caja)) return Problem(400, BboxInvalido);
                var nombre = string.IsNullOrWhiteSpace(escenario) ? AccesibilidadService.Actual : escenario.Trim();
                int? id = null;
                if (int.TryParse(nombre, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) id = n;
                else if (string.Equals(nombre, AccesibilidadService.Base, StringComparison.OrdinalIgnoreCase)) nombre = AccesibilidadService.Base;
                else if (string.Equals(nombre, AccesibilidadService.Actual, StringComparison.OrdinalIgnoreCase)) nombre = AccesibilidadService.Actual;
                else return Problem(400, EscenarioInvalido);

                var baseR = await accesibilidad.BaseAsync(cancellationToken);
                if (baseR is null) return Problem(503, RuteoEndpoints.SinGrafo);
                var poblacion = await datos.PoblacionAsync(cancellationToken);
                if (id is null)
                {
                    var r = nombre == AccesibilidadService.Base ? baseR : await accesibilidad.ActualAsync(cancellationToken);
                    if (r is null) return Problem(503, RuteoEndpoints.SinGrafo);
                    return Results.Ok(new { data = Respuesta(r, baseR, tipo, caja, poblacion, options), meta = new { } });
                }

                var guardado = await escenarios.ObtenerAsync(id.Value, cancellationToken);
                if (guardado is null) return Problem(404, EscenarioNoEncontrado);
                var celdas = await escenarios.ResultadosAsync(guardado.IdEscenario, tipo, cancellationToken);
                // The difference against the base only makes sense with the same graph and the same services.
                var comparable = string.Equals(guardado.SumaGrafo, baseR.Grafo.Archivo.Suma, StringComparison.OrdinalIgnoreCase) && guardado.SumaServicios == baseR.SumaServicios;
                return Results.Ok(new
                {
                    data = new
                    {
                        escenario = guardado.Tipo,
                        idEscenario = (int?)guardado.IdEscenario,
                        nombre = guardado.Nombre,
                        servicio = tipo,
                        instante = guardado.Instante,
                        hexagonos = Hexagonos(celdas, comparable ? baseR.PorTipo[tipo].Celdas : null, poblacion, caja),
                        resumen = ResumenGuardado(guardado.Resumen, tipo),
                        comparacionBase = comparable
                            ? "Diferencia contra el escenario base vigente (mismo grafo y mismos servicios)."
                            : "El escenario se calculó con otro grafo u otros servicios: no se compara con la base vigente.",
                        umbral = Umbral(celdas, poblacion, options),
                        fuentes = new
                        {
                            servicios = new { fuente = FuenteServicios(baseR.Servicios.Where(s => s.Tipo == tipo)), fecha = comparable ? baseR.Servicios.Where(s => s.Tipo == tipo).Max(s => s.FechaFuente) : null },
                            red = new
                            {
                                fuente = FuenteRed,
                                fecha = comparable ? DateTimeOffset.FromUnixTimeSeconds(baseR.Grafo.Grafo.Info.OsmSnapshotUnix) : (DateTimeOffset?)null,
                                idArchivoGrafo = guardado.IdArchivoGrafo,
                                sha256 = guardado.SumaGrafo
                            },
                            poblacion = poblacion.Count == 0 ? null : new { fuente = poblacion.Values.First().Fuente, fecha = poblacion.Values.Max(p => p.FechaFuente) },
                            restricciones = new { fuente = "Tramos del escenario simulado de la Mesa de escenarios.", cantidad = guardado.Tramos.Count, instante = (DateTimeOffset?)guardado.Instante }
                        },
                        calculo = new { ms = (double)guardado.DuracionCalculoMs, enCache = true, calculadoEn = guardado.Fecha }
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapGet("/api/analisis/escenarios", (IEscenarioRepository escenarios, AnalisisOptions options, ILogger<AccesibilidadService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la lista de escenarios", async () =>
            {
                var lista = await escenarios.ListarAsync(options.MaxEscenarios, cancellationToken);
                return Results.Ok(new
                {
                    data = new
                    {
                        items = lista.Select(e => new
                        {
                            id = e.IdEscenario,
                            tipo = e.Tipo,
                            nombre = e.Nombre,
                            fecha = e.Fecha,
                            instante = e.Instante,
                            cantidadTramos = e.Tramos.Count,
                            grafo = new { idArchivoGrafo = e.IdArchivoGrafo, idInstantanea = e.IdInstantanea, sha256 = e.SumaGrafo },
                            calculoMs = e.DuracionCalculoMs
                        })
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapPost("/api/analisis/escenarios", (EscenarioRequest? body, System.Security.Claims.ClaimsPrincipal principal, AccesibilidadService accesibilidad, GrafoVigenteService grafos, IEscenarioRepository escenarios, DatosAnalisis datos, RuteoOptions ruteo, AuthAuditService audit, TimeProvider time, ILogger<AccesibilidadService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el guardado de un escenario", async () =>
            {
                if (body is null) return Problem(400, TramosRequeridos);
                var nombre = string.IsNullOrWhiteSpace(body.Nombre) ? null : body.Nombre.Trim();
                if (nombre is { Length: > 120 }) return Problem(400, NombreLargo);
                if (grafos.Estado is not { } estado) return Problem(503, RuteoEndpoints.SinGrafo);
                var (error, tramos) = LeerTramos(body.Tramos, estado.Grafo, ruteo.MaxTramosPorConsulta);
                if (error is not null) return Problem(400, error);
                var ahora = time.GetUtcNow();
                // Engine restrictions are evaluated in whole Unix seconds.
                var instante = DateTimeOffset.FromUnixTimeSeconds((body.Instante ?? ahora).ToUnixTimeSeconds());
                var r = await accesibilidad.SimuladoAsync(tramos, instante, cancellationToken);
                if (r is null) return Problem(503, RuteoEndpoints.SinGrafo);
                var resumen = JsonSerializer.Serialize(TiposServicio.Todos.ToDictionary(t => t, t => new
                {
                    serviciosEnRed = r.PorTipo[t].ServiciosEnRed,
                    serviciosFueraDeRed = r.PorTipo[t].ServiciosFueraDeRed
                }));
                var guardado = await escenarios.GuardarAsync(new NuevoEscenario(
                    AccesibilidadService.Simulado, nombre, DateTimeOffset.FromUnixTimeSeconds(ahora.ToUnixTimeSeconds()), instante,
                    r.Grafo.Archivo.IdArchivoGrafo, r.Grafo.Archivo.IdInstantanea, r.Grafo.Archivo.Suma.ToLowerInvariant(), r.SumaServicios,
                    ruteo.MaxAjusteMetros, tramos, resumen, (int)Math.Ceiling(r.Ms),
                    TiposServicio.Todos.ToDictionary(t => t, t => r.PorTipo[t].Celdas)), cancellationToken);
                audit.Record("AlertaEscenarioGuardado", login: "cuenta:" + JwtTokenService.CuentaIdFromPrincipal(principal),
                    reason: string.Create(CultureInfo.InvariantCulture, $"escenario:{guardado.IdEscenario};tramos:{tramos.Count};ms:{r.Ms}"));
                var poblacion = await datos.PoblacionAsync(cancellationToken);
                var baseR = await accesibilidad.BaseAsync(cancellationToken);
                return Results.Created(
                    string.Create(CultureInfo.InvariantCulture, $"/api/analisis/accesibilidad?escenario={guardado.IdEscenario}&servicio=Hospital"),
                    new
                    {
                        data = new
                        {
                            escenario = EscenarioDto(guardado),
                            resultados = TiposServicio.Todos.ToDictionary(t => t, t => new
                            {
                                hexagonos = Hexagonos(r.PorTipo[t].Celdas, baseR?.SumaServicios == r.SumaServicios && baseR.Grafo.Archivo.Suma == r.Grafo.Archivo.Suma ? baseR.PorTipo[t].Celdas : null, poblacion, null),
                                resumen = Resumen(r.PorTipo[t])
                            }),
                            calculo = Calculo(r)
                        },
                        meta = new { }
                    });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy)
            .RequireRateLimiting(AccountRateLimits.PorCuenta);

        app.MapGet("/api/analisis/concentracion", (string? desde, string? hasta, string? categoria, string? tipo, IConteoReportesSource conteos, AccesibilidadService accesibilidad, DatosAnalisis datos, GrafoVigenteService grafos, AnalisisOptions options, ILogger<AccesibilidadService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la concentración de reportes", async () =>
            {
                if (!LeerFecha(desde, out var d) || !LeerFecha(hasta, out var h) || d >= h) return Problem(400, VentanaInvalida);
                string? cat = null;
                if (!string.IsNullOrWhiteSpace(categoria) && (cat = CategoriasIncidente.Normalizar(categoria)) is null) return Problem(400, CategoriaInvalida);
                int? idTipo = null;
                if (!string.IsNullOrWhiteSpace(tipo))
                {
                    if (!int.TryParse(tipo, NumberStyles.None, CultureInfo.InvariantCulture, out var t)) return Problem(400, TipoInvalido);
                    idTipo = t;
                }
                if (grafos.Estado is not { } estado) return Problem(503, RuteoEndpoints.SinGrafo);
                return Results.Ok(new { data = await Concentracion(new FiltroConcentracion(d, h, cat, idTipo), estado.Grafo, conteos, accesibilidad, datos, options, cancellationToken), meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapGet("/api/analisis/susceptibilidad", (string? bbox, DatosAnalisis datos, GrafoVigenteService grafos, AnalisisOptions options, ILogger<AccesibilidadService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la susceptibilidad por tramo", async () =>
            {
                if (string.IsNullOrWhiteSpace(bbox)) return Problem(400, BboxRequerido);
                if (Bbox.Parse(bbox) is not { } caja) return Problem(400, BboxInvalido);
                if (grafos.Estado is not { } estado) return Problem(503, RuteoEndpoints.SinGrafo);
                var grafo = estado.Grafo;
                var filas = await datos.SusceptibilidadAsync(grafo.Archivo.IdInstantanea, cancellationToken);
                var enCaja = filas
                    .Where(f => grafo.Geometria.TryGetValue(f.IdTramo, out var g) && Intersecta(g, caja))
                    .OrderBy(f => f.IdTramo).ToList();
                if (enCaja.Count > options.MaxTramosSusceptibilidad)
                    return Problem(400, $"El área tiene {enCaja.Count} tramos; acercá el mapa (máximo {options.MaxTramosSusceptibilidad} por consulta).");
                var primera = filas.FirstOrDefault();
                return Results.Ok(new
                {
                    data = new
                    {
                        idInstantanea = grafo.Archivo.IdInstantanea,
                        versionModelo = primera?.VersionModelo,
                        fuente = primera?.Fuente,
                        fechaModelo = primera?.FechaModelo,
                        clases = new[] { "Muy baja", "Baja", "Media", "Alta", "Muy alta" },
                        tramos = new
                        {
                            type = "FeatureCollection",
                            features = enCaja.Select(f => new
                            {
                                type = "Feature",
                                id = f.IdTramo,
                                geometry = TramosGeoJson.Linea(grafo.Geometria[f.IdTramo]),
                                properties = new { idTramo = f.IdTramo, indice = f.Indice, clase = f.Clase, versionModelo = f.VersionModelo }
                            })
                        },
                        nota = primera is null
                            ? $"No hay índice cargado en dbo.SusceptibilidadTramo para la instantánea vigente (IdInstantanea {grafo.Archivo.IdInstantanea}): cargarlo con analysis/sql/susceptibilidad_tramo.sql."
                            : NotaSusceptibilidad
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        return app;
    }

    private static object? ResumenGuardado(string json, string tipo)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty(tipo, out var r)) return null;
        var fuera = r.TryGetProperty("serviciosFueraDeRed", out var f) && f.ValueKind == JsonValueKind.Array ? f.EnumerateArray().Select(x => x.GetInt32()).ToArray() : [];
        return new
        {
            serviciosEnRed = r.TryGetProperty("serviciosEnRed", out var e) ? e.GetInt32() : 0,
            serviciosFueraDeRed = fuera.Length,
            idsServiciosFueraDeRed = fuera
        };
    }

    private static bool Intersecta(Coord[] linea, Bbox caja)
    {
        double minLat = double.MaxValue, maxLat = double.MinValue, minLon = double.MaxValue, maxLon = double.MinValue;
        foreach (var c in linea)
        {
            var lat = c.LatE7 / 1e7;
            var lon = c.LonE7 / 1e7;
            minLat = Math.Min(minLat, lat); maxLat = Math.Max(maxLat, lat);
            minLon = Math.Min(minLon, lon); maxLon = Math.Max(maxLon, lon);
        }
        return minLon <= caja.MaxLon && maxLon >= caja.MinLon && minLat <= caja.MaxLat && maxLat >= caja.MinLat;
    }

    /// <summary>
    /// Gi* (plan E9.2) over report counts per H3 resolution-9 cell. The study area is every cell with population data
    /// (dbo.Hexagonos) or with road-network nodes; its cells without reports count with 0.
    /// </summary>
    private static async Task<object> Concentracion(FiltroConcentracion filtro, GrafoCargado grafo, IConteoReportesSource fuente, AccesibilidadService accesibilidad, DatosAnalisis datos, AnalisisOptions options, CancellationToken cancellationToken)
    {
        var poblacion = await datos.PoblacionAsync(cancellationToken);
        var area = new SortedSet<ulong>(accesibilidad.CeldasDeRed(grafo));
        foreach (var id in poblacion.Keys) area.Add(unchecked((ulong)id));
        var conteos = await fuente.ContarAsync(filtro, cancellationToken);
        var valores = area.ToDictionary(c => c, _ => 0.0);
        int reportes = 0, fuera = 0;
        foreach (var c in conteos)
        {
            var cell = unchecked((ulong)c.Celda);
            if (valores.ContainsKey(cell))
            {
                valores[cell] += c.Reportes;
                reportes += c.Reportes;
            }
            else fuera += c.Reportes;
        }

        string? nota = null;
        var zonas = new List<object>();
        if (reportes == 0) nota = "No hay reportes en la ventana y los filtros elegidos dentro del área: no hay zonas para mostrar.";
        else if (valores.Count < 2) nota = "El área de estudio tiene menos de dos celdas: Gi* no se puede calcular.";
        else
        {
            var resultado = AlertaStats.GiStar(valores.Select(v => (v.Key, v.Value)).ToArray(), options.GiAnillos);
            foreach (var g in resultado.Where(g => g is { Z: not null, P: { } p } && p < options.GiAlfa).OrderByDescending(g => g.Z))
            {
                var id = unchecked((long)g.Cell);
                zonas.Add(new
                {
                    type = "Feature",
                    id = GeometriaHex.Id(id),
                    geometry = GeometriaHex.Poligono(id),
                    properties = new
                    {
                        idHex = GeometriaHex.Id(id),
                        reportes = (int)g.Value,
                        vecinos = g.Neighbors,
                        z = g.Z,
                        p = g.P,
                        concentracion = g.Z > 0 ? "Alta" : "Baja"
                    }
                });
            }
            if (zonas.Count == 0) nota = "Ninguna celda tiene una concentración estadísticamente significativa con estos filtros.";
        }

        return new
        {
            desde = filtro.Desde,
            hasta = filtro.Hasta,
            categoria = filtro.Categoria,
            idTipo = filtro.IdTipo,
            anillos = options.GiAnillos,
            alfa = options.GiAlfa,
            celdasAnalizadas = valores.Count,
            reportes,
            reportesFueraDelArea = fuera,
            zonas = new { type = "FeatureCollection", features = zonas },
            metodo = "Getis-Ord Gi* (alerta-core) con pesos binarios de " + options.GiAnillos.ToString(CultureInfo.InvariantCulture) +
                     " anillo(s) H3 de resolución 9 y valor p bilateral, sin corrección por comparaciones múltiples. Cuentan los reportes de la ventana salvo los rechazados y fusionados; las celdas del área sin reportes valen 0.",
            aviso = AvisoConcentracion,
            nota
        };
    }
}
