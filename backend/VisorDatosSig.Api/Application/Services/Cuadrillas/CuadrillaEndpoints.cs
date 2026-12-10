using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VisorDatosSig.Api;

public sealed record CrearOrdenRequest(Guid? IdIncidente, Guid? IdCuenta, string? Prioridad, string? Tipo, string? Indicaciones);
public sealed record CancelarOrdenRequest(string? Motivo);
public sealed record ReasignarOrdenRequest(Guid? IdCuenta);

/// <summary>
/// Crew orders API (plan Etapa 7, §7.4, §8; T22): create and list orders (Validador, Administrador), the crew's own orders,
/// the idempotent execution (only the owning Cuadrilla), cancellation, reassignment and the execution photo.
/// See <c>backend/docs/cuadrillas.md</c>.
/// </summary>
public static class CuadrillaEndpoints
{
    private const string NoDisponible = "Las órdenes de cuadrilla no están disponibles. Volvé a intentar en unos minutos.";
    private const string SinClave = "Falta la cabecera Idempotency-Key: generá una clave por ejecución y repetila en cada reintento.";
    private const string ClaveInvalida = "Idempotency-Key debe tener de 1 a 100 caracteres visibles, sin espacios.";
    private const string ClaveConOtraEjecucion = "Esta clave de idempotencia ya se usó con otra ejecución. Generá una clave nueva para una ejecución nueva.";
    private const string CuerpoInvalido = "Mandá la ejecución como multipart/form-data.";
    private const string ResultadoInvalido = "Indicá el resultado: Resuelto, NoResuelto u Observado.";
    private const string ObservacionLarga = "La observación puede tener hasta 500 caracteres.";
    private const string GpsInvalido = "Indicá la ubicación GPS con lat y lon (las dos o ninguna).";
    internal const string FechaInvalida = "Indicá fechaDispositivo en formato ISO 8601 con zona horaria (por ejemplo 2026-12-09T10:15:00-04:00).";
    private const string FotoInvalida = "La foto debe ser una imagen JPEG, PNG o WebP.";
    private const string FotoGrande = "La foto supera el tamaño máximo de 20 MB.";
    private const string Preventiva = "Las órdenes preventivas se crean con la alerta de lluvia, que todavía no está disponible. Creá una orden correctiva desde un incidente validado.";
    private const string FechasInvalidas = "desde y hasta van en formato ISO 8601 (por ejemplo 2026-12-09T00:00:00Z).";

    public static IServiceCollection AddAlertaCuadrillas(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<AuthAuditService>();
        // SQL Server storage (script 17). Tests register an in-memory implementation before calling this method.
        services.TryAddSingleton<ICuadrillaRepository, SqlCuadrillaRepository>();
        services.TryAddSingleton<CuadrillaService>();
        // §14.2: execution photos follow the 90-day retention of RetencionFotosService (registered by AddAlertaNotificaciones).
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IFuenteFotosVencidas, FotosDeEjecuciones>());
        // D19: account deletion cancels the crew's open orders and keeps its history anonymous.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICuentaDatosEliminables, OrdenesDeCuenta>());
        // C7: crew GPS during the shift (script 24, docs/cuadrillas-posicion.md).
        services.AddPosicionesCuadrilla();
        return services;
    }

    internal static IResult Problem(int status, string detail) =>
        Results.Problem(statusCode: status, title: status switch
        {
            400 => "Bad Request", 404 => "Not Found", 409 => "Conflict", 422 => "Unprocessable Entity", 503 => "Service Unavailable",
            _ => ((HttpStatusCode)status).ToString()
        }, detail: detail);

    internal static async Task<IResult> Seguro(ILogger logger, string operacion, Func<Task<IResult>> handler)
    {
        try
        {
            return await handler();
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not BadHttpRequestException and not JsonException)
        {
            logger.LogError(exception, "AlertaCuadrillas: falló {Operacion}.", operacion);
            return Problem(503, NoDisponible);
        }
    }

    private static bool EsEquipoRevisor(ClaimsPrincipal principal) =>
        principal.IsInRole(RolesAlerta.Validador) || principal.IsInRole(RolesAlerta.Administrador);

    private static async Task<IResult> OrdenResultado(ResultadoOrden r, CuadrillaService servicio, CancellationToken cancellationToken)
    {
        if (r.Orden is null) return Problem(r.Estado, r.Mensaje!);
        var dto = await servicio.EquipoAsync(r.Orden, cancellationToken);
        return r.Estado == 201
            ? Results.Created($"/api/cuadrillas/ordenes/{r.Orden.IdOrden}", new { data = dto, meta = new { } })
            : Results.Ok(new { data = dto, meta = new { } });
    }

    private static (bool Error, List<string> Estados, IResult? Problema) Estados(string? estado, IReadOnlyList<string> porDefecto)
    {
        var estados = new List<string>();
        if (string.IsNullOrWhiteSpace(estado)) return (false, porDefecto.ToList(), null);
        foreach (var valor in estado.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var normalizado = EstadosOrden.Normalizar(valor);
            if (normalizado is null) return (true, estados, Problem(400, $"Estado no válido: {valor}. Estados: {string.Join(", ", EstadosOrden.Todos)}."));
            if (!estados.Contains(normalizado)) estados.Add(normalizado);
        }
        return (false, estados, null);
    }

    private static bool Fecha(string? texto, out DateTimeOffset? fecha)
    {
        fecha = null;
        if (string.IsNullOrWhiteSpace(texto)) return true;
        if (!DateTimeOffset.TryParse(texto, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var valor)) return false;
        fecha = valor;
        return true;
    }

    /// <summary>SHA-256 (hex) of the parsed execution, so a retry is recognized whatever the multipart encoding; the photo counts by the hash of its uploaded bytes.</summary>
    private static string HashEjecucion(Guid idOrden, string resultado, string? observacion, double? lat, double? lon, DateTimeOffset fecha, byte[]? foto)
    {
        var fotoHash = foto is null ? null : Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(foto));
        var canonico = JsonSerializer.SerializeToUtf8Bytes(new object?[] { idOrden, resultado, observacion, lat, lon, fecha.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture), fotoHash });
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(canonico));
    }

    private static bool Coordenada(string? texto, double min, double max, out double valor) =>
        double.TryParse(texto, NumberStyles.Float, CultureInfo.InvariantCulture, out valor) && double.IsFinite(valor) && valor >= min && valor <= max;

    public static IEndpointRouteBuilder MapAlertaCuadrillas(this IEndpointRouteBuilder app)
    {
        // ---- Validador / Administrador ----

        app.MapPost("/api/cuadrillas/ordenes", (CrearOrdenRequest? body, ClaimsPrincipal principal, CuadrillaService servicio, ILogger<CuadrillaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el alta de la orden", async () =>
            {
                var tipo = body?.Tipo is null ? TiposOrden.Correctiva : TiposOrden.Normalizar(body.Tipo);
                if (tipo is null) return Problem(400, "Tipo de orden no válido: Correctiva o Preventiva.");
                if (tipo == TiposOrden.Preventiva) return Problem(422, Preventiva);
                if (body?.IdIncidente is not { } idIncidente) return Problem(400, "Indicá el incidente (idIncidente).");
                if (body.IdCuenta is not { } idCuenta) return Problem(400, "Indicá la cuenta de la cuadrilla (idCuenta).");
                if (PrioridadesOrden.Normalizar(body.Prioridad) is not { } prioridad) return Problem(400, "Indicá la prioridad: Alta, Media o Baja.");
                var indicaciones = string.IsNullOrWhiteSpace(body.Indicaciones) ? null : body.Indicaciones.Trim();
                if (indicaciones is { Length: > CuadrillaOptions.MaxIndicaciones }) return Problem(400, "Las indicaciones pueden tener hasta 500 caracteres.");
                var resultado = await servicio.CrearAsync(idIncidente, idCuenta, prioridad, indicaciones, JwtTokenService.CuentaIdFromPrincipal(principal), cancellationToken);
                return await OrdenResultado(resultado, servicio, cancellationToken);
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy)
            .RequireRateLimiting(AccountRateLimits.PorCuenta);

        app.MapGet("/api/cuadrillas/ordenes", (string? estado, Guid? cuenta, string? desde, string? hasta, int? page, int? pageSize, ICuadrillaRepository repositorio, CuadrillaService servicio, ILogger<CuadrillaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la lista de órdenes", async () =>
            {
                var (error, estados, problema) = Estados(estado, []);
                if (error) return problema!;
                if (!Fecha(desde, out var d) || !Fecha(hasta, out var h)) return Problem(400, FechasInvalidas);
                var pagina = await repositorio.ListarOrdenesAsync(new FiltroOrdenes(estados, cuenta, d, h, Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? 50, 1, 200)), cancellationToken);
                var items = new List<object>();
                foreach (var orden in pagina.Items) items.Add(await servicio.EquipoAsync(orden, cancellationToken));
                return Results.Ok(new { data = new { items, total = pagina.Total, page = pagina.Page, pageSize = pagina.PageSize }, meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        // T23: the crews a validator can pick (active accounts with the Cuadrilla role). Only id, name and open orders.
        app.MapGet("/api/cuadrillas/cuentas", (ICuadrillaRepository repositorio, ILogger<CuadrillaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la lista de cuadrillas", async () =>
            {
                var items = (await repositorio.ListarCuadrillasAsync(cancellationToken))
                    .Select(c => new { idCuenta = c.IdCuenta, nombre = c.Nombre, ordenesAbiertas = c.OrdenesAbiertas, codigo = c.Codigo }).ToList();
                return Results.Ok(new { data = new { items }, meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapGet("/api/cuadrillas/ordenes/{id:guid}", (Guid id, ClaimsPrincipal principal, ICuadrillaRepository repositorio, CuadrillaService servicio, ILogger<CuadrillaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el detalle de la orden", async () =>
            {
                var orden = await repositorio.ObtenerOrdenAsync(id, cancellationToken);
                // A crew only sees its own orders; any other id answers 404 without telling whether it exists.
                if (orden is null || (!EsEquipoRevisor(principal) && orden.IdCuenta != JwtTokenService.CuentaIdFromPrincipal(principal)))
                    return Problem(404, CuadrillaService.NoExiste);
                var ejecuciones = await repositorio.ListarEjecucionesAsync(id, cancellationToken);
                var dto = (Dictionary<string, object?>)(EsEquipoRevisor(principal) ? await servicio.EquipoAsync(orden, cancellationToken) : await servicio.CuadrillaAsync(orden, cancellationToken));
                dto["ejecuciones"] = ejecuciones.Select(CuadrillaDtos.Ejecucion).ToList();
                return Results.Ok(new { data = dto, meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaEquipoPolicy);

        app.MapPost("/api/cuadrillas/ordenes/{id:guid}/cancelar", (Guid id, CancelarOrdenRequest? body, ClaimsPrincipal principal, CuadrillaService servicio, ILogger<CuadrillaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la cancelación de la orden", async () =>
                await OrdenResultado(await servicio.CancelarAsync(id, JwtTokenService.CuentaIdFromPrincipal(principal), body?.Motivo, cancellationToken), servicio, cancellationToken)))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapPost("/api/cuadrillas/ordenes/{id:guid}/reasignar", (Guid id, ReasignarOrdenRequest? body, ClaimsPrincipal principal, CuadrillaService servicio, ILogger<CuadrillaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la reasignación de la orden", async () =>
            {
                if (body?.IdCuenta is not { } idCuenta) return Problem(400, "Indicá la cuenta de la cuadrilla (idCuenta).");
                return await OrdenResultado(await servicio.ReasignarAsync(id, idCuenta, JwtTokenService.CuentaIdFromPrincipal(principal), cancellationToken), servicio, cancellationToken);
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        app.MapGet("/api/cuadrillas/ejecuciones/{id:guid}/foto", (Guid id, ClaimsPrincipal principal, ICuadrillaRepository repositorio, IncidenteFotoStore fotos, HttpContext context, ILogger<CuadrillaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la foto de la ejecución", async () =>
            {
                var ejecucion = await repositorio.ObtenerEjecucionAsync(id, cancellationToken);
                if (ejecucion is null) return Problem(404, "La ejecución no existe.");
                if (!EsEquipoRevisor(principal))
                {
                    // A crew: only the photos of its own executions or of an order it holds now.
                    var yo = JwtTokenService.CuentaIdFromPrincipal(principal);
                    var orden = await repositorio.ObtenerOrdenAsync(ejecucion.IdOrden, cancellationToken);
                    if (ejecucion.IdCuenta != yo && orden?.IdCuenta != yo) return Problem(404, "La ejecución no existe.");
                }
                if (!ejecucion.TieneFoto || await fotos.BuscarAsync(ejecucion.FotoClave!, cancellationToken) is not { } foto) return Problem(404, "La ejecución no tiene foto.");
                context.Response.Headers.XContentTypeOptions = "nosniff";
                context.Response.Headers.CacheControl = "private, no-store";
                return Results.File(foto.Contenido, foto.ContentType);
            }))
            .RequireAuthorization(ApiAuthentication.AlertaEquipoPolicy);

        // ---- Cuadrilla ----

        app.MapGet("/api/cuadrillas/mis-ordenes", (string? estado, ClaimsPrincipal principal, ICuadrillaRepository repositorio, CuadrillaService servicio, ILogger<CuadrillaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "mis órdenes", async () =>
            {
                var (error, estados, problema) = Estados(estado, EstadosOrden.Abiertos);
                if (error) return problema!;
                var propias = await repositorio.ListarDeCuentaAsync(JwtTokenService.CuentaIdFromPrincipal(principal), estados, cancellationToken);
                var items = new List<object>();
                foreach (var orden in propias) items.Add(await servicio.CuadrillaAsync(orden, cancellationToken));
                return Results.Ok(new { data = new { items }, meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaCuadrillaPolicy);

        app.MapPost("/api/cuadrillas/ordenes/{id:guid}/ejecutar", (Guid id, HttpRequest request, HttpResponse response, ClaimsPrincipal principal, CuadrillaService servicio, ILogger<CuadrillaService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la ejecución", async () =>
            {
                if (!request.Headers.TryGetValue(IncidenteEndpoints.CabeceraIdempotencia, out var valores)) return Problem(400, SinClave);
                var clave = valores.Count == 1 ? valores[0] : null;
                if (clave is null || clave.Length is 0 or > IncidenteEndpoints.MaxClaveIdempotencia || clave.Any(c => c is < '!' or > '~')) return Problem(400, ClaveInvalida);
                if (!request.HasFormContentType) return Problem(400, CuerpoInvalido);
                var form = await request.ReadFormAsync(cancellationToken);

                if (ResultadosEjecucion.Normalizar(form["resultado"]) is not { } resultado) return Problem(400, ResultadoInvalido);
                string? observacion = form["observacion"];
                observacion = string.IsNullOrWhiteSpace(observacion) ? null : observacion.Trim();
                if (observacion is { Length: > CuadrillaOptions.MaxObservacion }) return Problem(400, ObservacionLarga);
                string? latTexto = form["lat"], lonTexto = form["lon"];
                double? lat = null, lon = null;
                if (!string.IsNullOrWhiteSpace(latTexto) || !string.IsNullOrWhiteSpace(lonTexto))
                {
                    if (!Coordenada(latTexto, -90, 90, out var la) || !Coordenada(lonTexto, -180, 180, out var lo)) return Problem(400, GpsInvalido);
                    (lat, lon) = (la, lo);
                }
                string? fechaTexto = form["fechaDispositivo"];
                // The offset is required: a device time without zone cannot be placed in time.
                if (string.IsNullOrWhiteSpace(fechaTexto) || !TieneZona(fechaTexto) ||
                    !DateTimeOffset.TryParse(fechaTexto, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fechaDispositivo))
                    return Problem(400, FechaInvalida);

                SanitizedEvidenceImage? foto = null;
                byte[]? subida = null;
                if (form.Files.GetFile("foto") is { Length: > 0 } archivo)
                {
                    if (archivo.Length > IncidenteOptions.MaxFotoBytes) return Problem(400, FotoGrande);
                    using var buffer = new MemoryStream((int)archivo.Length);
                    await archivo.CopyToAsync(buffer, cancellationToken);
                    subida = buffer.ToArray();
                    // S2: structure-based detection and metadata stripping (EXIF/GPS, XMP, comments), like incident photos.
                    foto = EvidenceImage.Sanitize(subida);
                    if (foto is null) return Problem(400, FotoInvalida);
                }

                var solicitud = new SolicitudEjecucion(id, clave, HashEjecucion(id, resultado, observacion, lat, lon, fechaDispositivo, subida), resultado, observacion, lat, lon, fechaDispositivo, foto);
                var r = await servicio.EjecutarAsync(JwtTokenService.CuentaIdFromPrincipal(principal), solicitud, cancellationToken);
                switch (r.Estado)
                {
                    case EstadoEjecucion.ClaveConOtraEjecucion: return Problem(422, ClaveConOtraEjecucion);
                    case EstadoEjecucion.NoEncontrada: return Problem(404, CuadrillaService.NoExiste);
                    case EstadoEjecucion.Cerrada: return Problem(409, $"La orden ya está {r.Orden!.Estado}: no admite más ejecuciones.");
                }
                var data = new { ejecucion = CuadrillaDtos.Ejecucion(r.Ejecucion!), orden = await servicio.CuadrillaAsync(r.Orden!, cancellationToken) };
                if (r.Estado == EstadoEjecucion.Repetida)
                {
                    response.Headers[IncidenteEndpoints.CabeceraRepetida] = "true";
                    return Results.Ok(new { data, meta = new { } });
                }
                return Results.Created($"/api/cuadrillas/ordenes/{id}", new { data, meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaCuadrillaPolicy)
            .RequireRateLimiting(AccountRateLimits.PorCuenta)
            .DisableAntiforgery();

        app.MapPosicionesCuadrilla();
        return app;
    }

    /// <summary>True when the ISO 8601 text ends with <c>Z</c> or a <c>±hh:mm</c> offset after the time.</summary>
    internal static bool TieneZona(string texto)
    {
        var t = texto.Trim();
        var separador = t.IndexOfAny(['T', 't', ' ']);
        if (separador < 0) return false;
        var hora = t[(separador + 1)..];
        return hora.EndsWith('Z') || hora.EndsWith('z') || hora.Contains('+') || hora.Contains('-');
    }
}

/// <summary>Execution photos under the 90-day retention (§14.2): <c>dbo.EjecucionesCuadrilla</c> rows and the files of <see cref="IncidenteFotoStore"/>.</summary>
public sealed class FotosDeEjecuciones(ICuadrillaRepository repositorio, IncidenteFotoStore store) : IFuenteFotosVencidas
{
    public string Nombre => "ejecuciones";
    public Task<IReadOnlyList<FotoVencida>> ListarAsync(DateTimeOffset limite, int maximo, CancellationToken cancellationToken) => repositorio.ListarFotosVencidasAsync(limite, maximo, cancellationToken);
    public Task BorrarArchivoAsync(FotoVencida foto, CancellationToken cancellationToken) => store.BorrarAsync(foto.Clave, cancellationToken);
    public Task<bool> MarcarEliminadaAsync(FotoVencida foto, DateTimeOffset ahora, CancellationToken cancellationToken) => repositorio.MarcarFotoEliminadaAsync(foto.Id, ahora, cancellationToken);
}

/// <summary>Account deletion step (D19): cancels the crew's open orders and unlinks its orders and executions, which stay anonymous. Idempotent.</summary>
public sealed class OrdenesDeCuenta(ICuadrillaRepository repositorio) : ICuentaDatosEliminables
{
    public string Nombre => "ordenes-cuadrilla-desvinculadas";

    public Task EliminarAsync(Guid idCuenta, DateTimeOffset now, CancellationToken cancellationToken) =>
        repositorio.DesvincularCuentaAsync(idCuenta, now, cancellationToken);
}
