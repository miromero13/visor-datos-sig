using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VisorDatosSig.Api;

public sealed record ActualizarUmbralItem(string? Nivel, decimal? UmbralMm, int? VentanaHoras, string? Fuente, string? FechaCalibracion);
public sealed record ActualizarUmbralesRequest(IReadOnlyList<ActualizarUmbralItem>? Umbrales);
public sealed record CrearOrdenPreventivaRequest(Guid? IdCuenta, string? Prioridad, string? IdElemento, string? TipoElemento, string? NombreElemento, string? Indicaciones);

/// <summary>
/// Rain alert API (plan §6 E9.4, §8; D8, D23, D35, P9; T26):
/// <list type="bullet">
/// <item><c>GET /api/public/clima/alerta</c> (anonymous): current alert level with source, date and stale indicator.</item>
/// <item><c>GET /api/clima/alerta/prioridades</c> (Validador/Administrador): prioritized sumideros/canales near high-susceptibility segments.</item>
/// <item><c>POST /api/clima/alerta/ordenes-preventivas</c> (Validador/Administrador): creates a preventive crew order via <see cref="CuadrillaService"/>.</item>
/// <item><c>GET / PUT /api/admin/clima/umbrales</c> and <c>POST /api/admin/clima/sondear</c> (Administrador): threshold calibration and manual poll.</item>
/// </list>
/// </summary>
public static class AlertaLluviaEndpoints
{
    private const string NoDisponible = "El servicio de alerta de lluvia no está disponible. Volvé a intentar en unos minutos.";

    public static IServiceCollection AddAlertaLluvia(this IServiceCollection services, IConfiguration configuration)
    {
        var options = AlertaLluviaOptions.From(configuration);
        services.TryAddSingleton(options);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<AuthAuditService>();
        services.TryAddSingleton<IAlertaLluviaRepository, SqlAlertaLluviaRepository>();
        services.TryAddSingleton<IRedDrenajeRepository, SqlRedDrenajeRepository>();
        // S30 C4: hourly series of every poll (script 23).
        services.TryAddSingleton<ILluviaHorariaRepository, SqlLluviaHorariaRepository>();
        // Retention of that series (AlertaLluvia__RetencionHorariaDias); this module is the only owner of the purge.
        services.TryAddSingleton<RetencionLluviaHoraria>();
        services.AddHostedService<RetencionLluviaHorariaHostedService>();
        services.TryAddSingleton<IOpenMeteoClient>(sp => new OpenMeteoHttpClient(
            new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(15) }) { Timeout = Timeout.InfiniteTimeSpan },
            sp.GetRequiredService<AlertaLluviaOptions>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<OpenMeteoHttpClient>>()));
        services.TryAddSingleton<AlertaLluviaService>();
        services.AddHostedService<AlertaLluviaHostedService>();
        return services;
    }

    private static IResult Problem(int status, string detail) =>
        Results.Problem(statusCode: status, title: status switch
        {
            400 => "Bad Request", 404 => "Not Found", 409 => "Conflict", 422 => "Unprocessable Entity", 502 => "Bad Gateway", 503 => "Service Unavailable",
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
            logger.LogError(exception, "AlertaLluvia: falló {Operacion}.", operacion);
            return Problem(503, NoDisponible);
        }
    }

    public static IEndpointRouteBuilder MapAlertaLluvia(this IEndpointRouteBuilder app)
    {
        // ---- Público (D8, D23, D35, P9) ----

        app.MapGet("/api/public/clima/alerta", (AlertaLluviaService servicio, AlertaLluviaOptions options, TimeProvider time, ILogger<AlertaLluviaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la consulta pública de alerta de lluvia", async () =>
            {
                var ultima = await servicio.ObtenerUltimaAsync(cancellationToken);
                return Results.Ok(new { data = AlertaDtos.Publica(ultima, options, time.GetUtcNow()), meta = new { } });
            }))
            .AllowAnonymous()
            .RequireRateLimiting(AccountRateLimits.PublicoPorIp);

        // S30 C4: the stored hourly series (last 6 h observed, next 12 h forecast); never invented, empty before the first poll.
        app.MapGet("/api/public/clima/pronostico", (AlertaLluviaService servicio, ILogger<AlertaLluviaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el pronóstico por hora", async () =>
            {
                var pronostico = await servicio.PronosticoAsync(cancellationToken);
                return Results.Ok(new
                {
                    data = new
                    {
                        generadoEn = pronostico.GeneradoEn,
                        fuente = PronosticoLluvia.Fuente,
                        umbralMmHora = pronostico.UmbralMmHora,
                        horas = pronostico.Horas.Select(h => new { hora = h.Hora, precipitacionMm = h.PrecipitacionMm, observada = h.Observada })
                    },
                    meta = new { }
                });
            }))
            .AllowAnonymous()
            .RequireRateLimiting(AccountRateLimits.PublicoPorIp);

        // ---- Validador / Administrador ----

        app.MapGet("/api/clima/alerta/prioridades", (AlertaLluviaService servicio, AlertaLluviaOptions options, TimeProvider time, ILogger<AlertaLluviaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la lista priorizada de drenajes", async () =>
            {
                var resultado = await servicio.PrioridadesAsync(cancellationToken);
                return Results.Ok(new
                {
                    data = new
                    {
                        alertaActiva = resultado.AlertaActiva,
                        mensaje = resultado.Mensaje,
                        alerta = AlertaDtos.Publica(resultado.Alerta, options, time.GetUtcNow()),
                        items = resultado.Items.Select(i => new
                        {
                            origen = i.Origen,
                            idElemento = i.IdElemento,
                            tipo = i.Tipo,
                            nombre = i.Nombre,
                            lat = i.Lat,
                            lon = i.Lon,
                            idTramoCercano = i.IdTramoCercano,
                            susceptibilidadIndice = i.SusceptibilidadIndice,
                            susceptibilidadClase = i.SusceptibilidadClase,
                            distanciaM = i.DistanciaM,
                            prioridadSugerida = i.PrioridadSugerida
                        }).ToList()
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapPost("/api/clima/alerta/ordenes-preventivas", (CrearOrdenPreventivaRequest? body, ClaimsPrincipal principal, AlertaLluviaService servicio, CuadrillaService cuadrillas, ILogger<AlertaLluviaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el alta de orden preventiva", async () =>
            {
                if (body?.IdCuenta is not { } idCuenta) return Problem(400, "Indicá la cuenta de la cuadrilla (idCuenta).");
                var prioridad = string.IsNullOrWhiteSpace(body.Prioridad) ? PrioridadesOrden.Alta : PrioridadesOrden.Normalizar(body.Prioridad);
                if (prioridad is null) return Problem(400, "Indicá la prioridad: Alta, Media o Baja.");
                var resultado = await servicio.CrearOrdenPreventivaAsync(
                    idCuenta, prioridad, body.IdElemento, body.TipoElemento, body.NombreElemento, body.Indicaciones,
                    JwtTokenService.CuentaIdFromPrincipal(principal), cancellationToken);
                if (resultado.Orden is null) return Problem(resultado.Estado, resultado.Mensaje!);
                var dto = await cuadrillas.EquipoAsync(resultado.Orden, cancellationToken);
                return Results.Created($"/api/cuadrillas/ordenes/{resultado.Orden.IdOrden}", new { data = dto, meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy)
            .RequireRateLimiting(AccountRateLimits.PorCuenta);

        // ---- Administrador ----

        app.MapGet("/api/admin/clima/umbrales", (AlertaLluviaService servicio, ILogger<AlertaLluviaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la consulta de umbrales de lluvia", async () =>
            {
                var umbrales = await servicio.ListarUmbralesAsync(cancellationToken);
                return Results.Ok(new
                {
                    data = new
                    {
                        calibrado = umbrales.Any(u => u.Calibrado),
                        umbrales = umbrales.Select(AlertaDtos.Umbral).ToList()
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        app.MapPut("/api/admin/clima/umbrales", (ActualizarUmbralesRequest? body, ClaimsPrincipal principal, AlertaLluviaService servicio, ILogger<AlertaLluviaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la actualización de umbrales de lluvia", async () =>
            {
                if (body?.Umbrales is null || body.Umbrales.Count == 0)
                    return Problem(400, "Indicá al menos un umbral en el arreglo umbrales.");

                var cambios = new List<CambioUmbral>();
                foreach (var item in body.Umbrales)
                {
                    if (string.IsNullOrWhiteSpace(item.Nivel))
                        return Problem(400, "Indicá el nivel (Amarilla, Naranja o Roja) en cada umbral.");
                    DateOnly? fecha = null;
                    if (!string.IsNullOrWhiteSpace(item.FechaCalibracion))
                    {
                        if (!DateOnly.TryParseExact(item.FechaCalibracion.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                            return Problem(400, $"La fechaCalibracion de {item.Nivel} debe ir en formato YYYY-MM-DD.");
                        fecha = parsed;
                    }
                    cambios.Add(new CambioUmbral(item.Nivel, item.UmbralMm, item.VentanaHoras, item.Fuente, fecha));
                }

                var resultado = await servicio.ActualizarUmbralesAsync(cambios, JwtTokenService.CuentaIdFromPrincipal(principal), cancellationToken);
                if (!resultado.Ok) return Problem(400, resultado.Error!);
                return Results.Ok(new
                {
                    data = new
                    {
                        calibrado = resultado.Umbrales.Any(u => u.Calibrado),
                        umbrales = resultado.Umbrales.Select(AlertaDtos.Umbral).ToList()
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        app.MapPost("/api/admin/clima/sondear", (AlertaLluviaService servicio, AlertaLluviaOptions options, TimeProvider time, ILogger<AlertaLluviaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el sondeo manual de Open-Meteo", async () =>
            {
                try
                {
                    var alerta = await servicio.SondearAsync(cancellationToken);
                    return Results.Ok(new { data = AlertaDtos.Publica(alerta, options, time.GetUtcNow()), meta = new { } });
                }
                catch (Exception exception) when (exception is HttpRequestException or InvalidDataException)
                {
                    logger.LogWarning(exception, "AlertaLluvia: Open-Meteo falló en sondeo manual.");
                    return Problem(502, "No se pudo consultar Open-Meteo en este momento. Volvé a intentar en unos minutos.");
                }
            }))
            .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy);

        return app;
    }
}
