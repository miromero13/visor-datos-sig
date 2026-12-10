using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VisorDatosSig.Api;

public sealed record SincronizarPrevisualizarRequest(string[]? Tipos, string? Preset, BboxRequest? Bbox);

public sealed record SincronizarAplicarItemRequest(
    string? OsmTipo,
    long OsmId,
    string? Tipo,
    string? Nombre,
    double Lat,
    double Lon,
    string? Direccion,
    string? ReferenciaZona,
    string? Telefono,
    string? Horario,
    string? MetadatosJson);

public sealed record SincronizarAplicarRequest(SincronizarAplicarItemRequest[]? Items);

public sealed record GeocodificarInversaRequest(double? Lat, double? Lon);

public static class ServiciosExternosEndpoints
{
    private const int MaxItemsAplicarPorLote = 5000;

    public static IServiceCollection AddCatalogoExterno(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(CatalogoExternoOptions.From(configuration));
        services.TryAddSingleton<IOverpassClient>(sp =>
        {
            var http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(15) })
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
            return new OverpassHttpClient(http, sp.GetRequiredService<CatalogoExternoOptions>(), sp.GetRequiredService<ILogger<OverpassHttpClient>>());
        });
        services.TryAddSingleton<INominatimClient>(sp =>
        {
            var http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(15) })
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
            return new NominatimHttpClient(http, sp.GetRequiredService<CatalogoExternoOptions>(), sp.GetRequiredService<ILogger<NominatimHttpClient>>());
        });
        services.TryAddSingleton<SincronizacionServiciosService>();
        return services;
    }

    private static IResult Problem(int status, string detail) =>
        Results.Problem(statusCode: status, title: status switch
        {
            400 => "Bad Request",
            502 => "Bad Gateway",
            503 => "Service Unavailable",
            _ => ((HttpStatusCode)status).ToString()
        }, detail: detail);

    private static bool CoordenadaEnBolivia(double lat, double lon) =>
        double.IsFinite(lat) && double.IsFinite(lon)
        && lat is >= -23.0 and <= -9.0
        && lon is >= -70.0 and <= -57.0;

    public static IEndpointRouteBuilder MapCatalogoExterno(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/admin/servicios/sincronizar/previsualizar", async (
            SincronizarPrevisualizarRequest? body,
            SincronizacionServiciosService sync,
            ITiposServicioRepository tiposRepo,
            ILogger<SincronizacionServiciosService> logger,
            CancellationToken ct) =>
        {
            if (body is null) return Problem(400, "Indicá las categorías y el área a consultar en OpenStreetMap.");

            BboxRequest? bbox = body.Bbox;
            if (bbox is null && !string.IsNullOrWhiteSpace(body.Preset))
            {
                var preset = CatalogoServiciosEndpoints.PresetsCobertura.FirstOrDefault(
                    p => string.Equals(p.Codigo, body.Preset.Trim(), StringComparison.OrdinalIgnoreCase));
                if (preset is null) return Problem(400, "Preset inválido. Usá santa-cruz o gran-santa-cruz.");
                bbox = new BboxRequest(preset.Sur, preset.Oeste, preset.Norte, preset.Este);
            }
            if (bbox is null
                || !CoordenadaEnBolivia(bbox.Sur, bbox.Oeste)
                || !CoordenadaEnBolivia(bbox.Norte, bbox.Este)
                || bbox.Sur > bbox.Norte || bbox.Oeste > bbox.Este)
            {
                return Problem(400, "Indicá un rectángulo bbox válido dentro de Bolivia (sur <= norte, oeste <= este).");
            }
            // Prevent accidental nationwide Overpass queries that time out.
            if ((bbox.Norte - bbox.Sur) > 1.5 || (bbox.Este - bbox.Oeste) > 1.5)
                return Problem(400, "El área supera el límite de consulta a Overpass (máximo 1,5° × 1,5°). Acercá el mapa o usá el preset Gran Santa Cruz.");

            var catalogo = await tiposRepo.ListarAsync(soloActivos: true, ct);
            var tipos = body.Tipos is { Length: > 0 }
                ? body.Tipos.Select(t => TiposServicio.NormalizarEnCatalogo(t, catalogo)).Where(t => t is not null).Select(t => t!).Distinct().ToList()
                : catalogo.Where(t => !string.IsNullOrWhiteSpace(t.TagOsmQuery)).Select(t => t.Codigo).ToList();
            if (tipos.Count == 0)
                return Problem(400, "Ninguna de las categorías elegidas tiene consulta OSM configurada.");

            try
            {
                var resultado = await sync.PrevisualizarAsync(tipos, bbox, ct);
                return Results.Ok(new
                {
                    data = new
                    {
                        resumen = new
                        {
                            totalConsultados = resultado.Items.Count,
                            nuevos = resultado.Nuevos,
                            actualizables = resultado.Actualizables,
                            protegidosManuales = resultado.ProtegidosManuales,
                            sinCambios = resultado.SinCambios
                        },
                        fuente = resultado.Fuente,
                        consultadoEn = resultado.ConsultadoEn,
                        items = resultado.Items
                    },
                    meta = new { }
                });
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or JsonException or TaskCanceledException)
            {
                logger.LogWarning(ex, "Overpass API no respondió correctamente en la previsualización.");
                return Problem(502, "OpenStreetMap / Overpass no respondió a tiempo. Volvé a intentar en unos minutos o probá con un área más chica.");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error inesperado en la previsualización de servicios OSM.");
                return Problem(503, "No se pudo completar la consulta externa. Volvé a intentar.");
            }
        })
        .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy)
        .RequireRateLimiting(AccountRateLimits.PorCuenta);

        app.MapPost("/api/admin/servicios/sincronizar/aplicar", async (
            SincronizarAplicarRequest? body,
            ClaimsPrincipal principal,
            SincronizacionServiciosService sync,
            ITiposServicioRepository tiposRepo,
            AuthAuditService audit,
            TimeProvider time,
            ILogger<SincronizacionServiciosService> logger,
            CancellationToken ct) =>
        {
            if (body?.Items is not { Length: > 0 })
                return Problem(400, "Seleccioná al menos un punto para importar.");
            if (body.Items.Length > MaxItemsAplicarPorLote)
                return Problem(400, $"Podés importar hasta {MaxItemsAplicarPorLote} puntos por lote.");

            var catalogo = await tiposRepo.ListarAsync(soloActivos: true, ct);
            var ahora = time.GetUtcNow();
            var dedup = new Dictionary<(string OsmTipo, long OsmId), ServicioSyncWriteItem>();
            foreach (var i in body.Items)
            {
                var osmTipo = i.OsmTipo?.Trim().ToUpperInvariant();
                if (osmTipo is not ("N" or "W" or "R") || i.OsmId <= 0)
                    return Problem(400, "Cada elemento importado debe incluir un identificador OSM válido (N, W o R).");
                var tipo = TiposServicio.NormalizarEnCatalogo(i.Tipo, catalogo);
                if (tipo is null) return Problem(400, $"Categoría no válida o inactiva: «{i.Tipo}».");
                if (!CoordenadaEnBolivia(i.Lat, i.Lon))
                    return Problem(400, "Todas las coordenadas importadas deben estar dentro de Bolivia.");

                dedup[(osmTipo, i.OsmId)] = new ServicioSyncWriteItem(
                    osmTipo, i.OsmId, tipo,
                    Recortar(i.Nombre, 255), i.Lat, i.Lon,
                    Recortar(i.Direccion, 300), Recortar(i.ReferenciaZona, 150),
                    Recortar(i.Telefono, 80), Recortar(i.Horario, 120),
                    Recortar(i.MetadatosJson, 4000),
                    SincronizacionServiciosService.FuenteOverpass, ahora);
            }
            var validos = dedup.Values.ToList();

            try
            {
                var actor = "cuenta:" + JwtTokenService.CuentaIdFromPrincipal(principal);
                var aplicado = await sync.AplicarAsync(validos, actor, ct);
                audit.Record("AlertaServiciosSincronizados", login: actor,
                    reason: $"insertados:{aplicado.Insertados};actualizados:{aplicado.Actualizados};protegidos:{aplicado.OmitidosProtegidos}");
                return Results.Ok(new { data = aplicado, meta = new { } });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Error al aplicar la sincronización de servicios OSM.");
                return Problem(503, "No se pudieron guardar los puntos sincronizados. Volvé a intentar.");
            }
        })
        .RequireAuthorization(ApiAuthentication.AlertaAdministradorPolicy)
        .RequireRateLimiting(AccountRateLimits.PorCuenta);

        app.MapPost("/api/admin/servicios/geocodificar-inversa", async (
            GeocodificarInversaRequest? body,
            INominatimClient nominatim,
            ILogger<SincronizacionServiciosService> logger,
            CancellationToken ct) =>
        {
            if (body?.Lat is not { } lat || body.Lon is not { } lon || !CoordenadaEnBolivia(lat, lon))
                return Problem(400, "Indicá coordenadas válidas dentro de Bolivia.");

            try
            {
                var res = await nominatim.GeocodificarInversaAsync(lat, lon, ct);
                return Results.Ok(new { data = res, meta = new { } });
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
            {
                logger.LogWarning(ex, "Nominatim no respondió al geocodificar ({Lat}, {Lon}).", lat, lon);
                return Problem(502, "No se pudo consultar la dirección en Nominatim. Podés escribirla manualmente.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Error inesperado al geocodificar ({Lat}, {Lon}).", lat, lon);
                return Problem(503, "No se pudo consultar la dirección en este momento. Podés escribirla manualmente.");
            }
        })
        .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy)
        .RequireRateLimiting(AccountRateLimits.PorCuenta);

        return app;
    }

    private static string? Recortar(string? texto, int max) =>
        string.IsNullOrWhiteSpace(texto) ? null : (texto.Trim().Length <= max ? texto.Trim() : texto.Trim()[..max]);
}
