using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VisorDatosSig.Api;

/// <summary>
/// Sala de situación API (plan de la Sala, fases 2 y 3; S30 C5 and C6), Validador or Administrador:
/// <list type="bullet">
/// <item><c>GET /api/sala/eventos?desde=</c>: the stored hub events of the last 6 h (at most 200, newest first).</item>
/// <item><c>GET /api/sala/linea-tiempo?desde=&amp;hasta=</c>: 10-minute report buckets, incidents with their moments,
/// restriction intervals with geometry and the observed rain per hour of a window of at most 6 h.</item>
/// </list>
/// A hosted job deletes the events older than <c>Sala__RetencionEventosHoras</c>. See <c>backend/docs/sala.md</c>.
/// </summary>
public static class SalaEndpoints
{
    private const string NoDisponible = "La sala de situación no está disponible. Volvé a intentar en unos minutos.";

    public static IServiceCollection AddAlertaSala(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(SalaOptions.From(configuration));
        services.TryAddSingleton(TimeProvider.System);
        // SQL Server storage (script 23 and the incident/restriction tables). Tests register in-memory implementations.
        services.TryAddSingleton<IEventosOperacionRepository, SqlEventosOperacionRepository>();
        services.TryAddSingleton<ILineaTiempoRepository, SqlLineaTiempoRepository>();
        services.TryAddSingleton<ILluviaHorariaRepository, SqlLluviaHorariaRepository>();
        services.TryAddSingleton<RetencionEventosOperacion>();
        services.AddHostedService<RetencionEventosHostedService>();
        return services;
    }

    private static IResult Problem(int status, string detail) =>
        Results.Problem(statusCode: status, title: status switch
        {
            400 => "Bad Request", 503 => "Service Unavailable",
            _ => ((HttpStatusCode)status).ToString()
        }, detail: detail);

    private static async Task<IResult> Seguro(ILogger logger, string operacion, Func<Task<IResult>> handler)
    {
        try
        {
            return await handler();
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not BadHttpRequestException)
        {
            logger.LogError(exception, "AlertaSala: falló {Operacion}.", operacion);
            return Problem(503, NoDisponible);
        }
    }

    public static IEndpointRouteBuilder MapAlertaSala(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/sala/eventos", (string? desde, ClaimsPrincipal principal, IEventosOperacionRepository eventos, TimeProvider time, ILogger<SalaOptions> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "los eventos", async () =>
            {
                var (ok, inicio) = VentanaSala.DesdeEventos(desde, time.GetUtcNow());
                if (!ok) return Problem(400, VentanaSala.DesdeInvalido);
                var roles = EventosOperacion.Equipo.Where(principal.IsInRole).ToList();
                var lista = await eventos.ListarAsync(inicio, VentanaSala.MaxEventos, roles, JwtTokenService.CuentaIdFromPrincipal(principal), cancellationToken);
                return Results.Ok(new
                {
                    data = new
                    {
                        items = lista.Select(e =>
                        {
                            using var datos = JsonDocument.Parse(e.Datos);
                            return new { id = e.Id, ocurridoEn = e.OcurridoEn, tipo = e.Tipo, datos = datos.RootElement.Clone() };
                        }).ToList()
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapGet("/api/sala/linea-tiempo", (string? desde, string? hasta, ILineaTiempoRepository linea, ILluviaHorariaRepository lluvia, IncidenteService incidentes, GrafoVigenteService grafos, TimeProvider time, ILogger<SalaOptions> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la línea de tiempo", async () =>
            {
                var ventana = VentanaSala.LineaTiempo(desde, hasta, time.GetUtcNow());
                if (ventana.Error is not null) return Problem(400, ventana.Error);
                var (inicio, fin) = ventana.Ventana;
                var lista = await linea.ListarIncidentesAsync(inicio, fin, cancellationToken);
                var restricciones = await linea.ListarRestriccionesAsync(inicio, fin, cancellationToken);
                var serie = await lluvia.ListarAsync(inicio, fin, cancellationToken);
                var tipos = await incidentes.TiposAsync(cancellationToken);
                var grafo = grafos.Estado?.Grafo;
                return Results.Ok(new
                {
                    data = new
                    {
                        desde = inicio,
                        hasta = fin,
                        cubetas = LineaTiempo.Cubetas(inicio, fin, lista.Select(i => i.ReportadoEn)).Select(c => new { inicio = c.Inicio, reportes = c.Reportes }),
                        incidentes = lista.OrderBy(i => i.ReportadoEn).Select(i => new
                        {
                            id = i.Id,
                            codigo = i.Codigo,
                            idTipo = i.IdTipo,
                            categoria = tipos.GetValueOrDefault(i.IdTipo)?.Categoria,
                            lat = i.Lat,
                            lon = i.Lon,
                            reportadoEn = i.ReportadoEn,
                            validadoEn = i.ValidadoEn,
                            cerradoEn = i.CerradoEn,
                            estado = i.Estado
                        }),
                        restricciones = restricciones.Select(r => new
                        {
                            id = r.Id,
                            idIncidente = r.IdIncidente,
                            tipo = r.Tipo,
                            desde = r.Desde,
                            hasta = r.Hasta,
                            // From the loaded graph, like every segment geometry of the API; null for another snapshot.
                            geometria = grafo is not null && r.IdInstantanea == grafo.Archivo.IdInstantanea && grafo.Geometria.TryGetValue(r.IdTramo, out var coords)
                                ? TramosGeoJson.Linea(coords)
                                : null
                        }),
                        lluviaObservada = serie.Horas.Where(h => h.Observada).Select(h => new { hora = h.Hora, mm = h.PrecipitacionMm })
                    },
                    meta = new { }
                });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        return app;
    }
}

/// <summary>Deletes the hub events older than <c>Sala__RetencionEventosHoras</c> every hour (S30 C5).</summary>
internal sealed class RetencionEventosHostedService(RetencionEventosOperacion retencion, ILogger<RetencionEventosHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(SalaOptions.IntervaloPurga);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    var borrados = await retencion.PurgarAsync(stoppingToken);
                    if (borrados > 0) logger.LogInformation("AlertaSala: {Cantidad} eventos del historial vencidos borrados.", borrados);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "AlertaSala: falló el borrado de eventos vencidos; se reintenta en la próxima pasada.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
