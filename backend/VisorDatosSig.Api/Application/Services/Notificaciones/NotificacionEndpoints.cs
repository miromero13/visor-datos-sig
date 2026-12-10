using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VisorDatosSig.Api;

public sealed record LugarRequest(string? Nombre, double? Lat, double? Lon, bool? RecibirAvisos);
public sealed record DispositivoRequest(string? Token, string? Plataforma, bool? AvisosPendientes);

/// <summary>
/// Notifications and retention (plan Etapa 8, §8; PT-28, PT-29, PT-47): saved places, push devices, zone notices on
/// validation, the push of pending reports to validators and the 90-day photo retention job.
/// See <c>backend/docs/notificaciones.md</c>.
/// </summary>
public static class NotificacionEndpoints
{
    private const string NoDisponible = "Las notificaciones no están disponibles. Volvé a intentar en unos minutos.";
    private const string NombreInvalido = "Poné un nombre para el lugar (hasta 100 caracteres).";
    private const string UbicacionInvalida = "Indicá la ubicación del lugar con lat y lon.";
    private const string UbicacionFija = "La ubicación de un lugar no se cambia: borralo y guardá uno nuevo.";
    private const string SinCambios = "Indicá el nombre o recibirAvisos para cambiar.";
    private const string TokenFaltante = "Falta el token de notificaciones del dispositivo.";
    private const string TokenInvalido = "El token de notificaciones no es válido.";
    private const string PlataformaInvalida = "Plataforma no válida. Usá Android o Web.";
    private const int MaxToken = 512;

    public static IServiceCollection AddAlertaNotificaciones(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(NotificacionOptions.From(configuration));
        services.TryAddSingleton(FcmOptions.From(configuration));
        services.TryAddSingleton(RetencionOptions.From(configuration));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IH3Indexer, NativeH3Indexer>();
        // Exact H3 k-ring of alerta-ffi (alerta_h3_grid_disk), the same h3o as the cells of incidents and places.
        services.TryAddSingleton<IH3Vecindad, NativeH3Vecindad>();
        // SQL Server storage (scripts 13, 14 and 15). Tests register in-memory implementations before calling this method.
        services.TryAddSingleton<ILugarRepository, SqlLugarRepository>();
        services.TryAddSingleton<IDispositivoPushRepository, SqlDispositivoPushRepository>();
        services.TryAddSingleton<INotificacionRepository, SqlNotificacionRepository>();
        // Durable outbox (T30, script 20): every notification is stored before it is sent and retried after failures.
        services.TryAddSingleton<IBandejaNotificaciones, SqlBandejaNotificaciones>();
        services.TryAddSingleton<IIncidenteFotosRepository, SqlIncidenteFotosRepository>();
        services.TryAddSingleton<IPushSender>(sp => new FcmHttpV1Sender(
            sp.GetRequiredService<FcmOptions>(),
            new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(15) }) { Timeout = Timeout.InfiniteTimeSpan },
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<FcmHttpV1Sender>>()));
        services.TryAddSingleton<ColaNotificaciones>();
        services.TryAddSingleton<NotificacionService>();
        services.TryAddSingleton<DespachadorNotificaciones>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IIncidenteObservador, NotificacionObservador>());
        // Etapa 7: the push of a new crew order to the assigned account.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IOrdenCuadrillaObservador, NotificacionObservador>());
        services.AddHostedService<NotificacionHostedService>();
        // §14.2 retention: incident photos here; crew execution photos are added by AddAlertaCuadrillas (FotosDeEjecuciones).
        services.AddAlmacenamientoFotos(configuration);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IFuenteFotosVencidas, FotosDeIncidentes>());
        services.TryAddSingleton<RetencionFotosService>();
        services.AddHostedService<RetencionFotosHostedService>();
        // Account deletion (D19, V21): places, devices, zone subscriptions and sent notifications are removed by
        // SqlDatosDeCuenta, registered with the accounts module (CuentaEndpoints.AddAlertaCuentas).
        return services;
    }

    private static IResult Problem(int status, string detail) =>
        Results.Problem(statusCode: status, title: status switch
        {
            400 => "Bad Request", 404 => "Not Found", 409 => "Conflict", 503 => "Service Unavailable",
            _ => ((HttpStatusCode)status).ToString()
        }, detail: detail);

    /// <summary>Storage failures become a fixed 503 (the SQL detail only goes to the log).</summary>
    private static async Task<IResult> Seguro(ILogger logger, string operacion, Func<Task<IResult>> handler)
    {
        try
        {
            return await handler();
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not BadHttpRequestException and not JsonException)
        {
            logger.LogError(exception, "Notificaciones: falló {Operacion}.", operacion);
            return Problem(503, NoDisponible);
        }
    }

    private static object LugarDto(LugarGuardado l) => new
    {
        id = l.IdLugar,
        nombre = l.Nombre,
        lat = l.Lat,
        lon = l.Lon,
        recibirAvisos = l.RecibirAvisos,
        fechaAlta = l.FechaAlta
    };

    private static object DispositivoDto(DispositivoPush d) => new
    {
        id = d.IdDispositivo,
        plataforma = d.Plataforma,
        activo = d.Activo,
        avisosPendientes = d.AvisosPendientes,
        fechaRegistro = d.FechaRegistro
    };

    public static IEndpointRouteBuilder MapAlertaNotificaciones(this IEndpointRouteBuilder app)
    {
        // ---- Lugares guardados ----

        app.MapGet("/api/lugares", (ClaimsPrincipal principal, ILugarRepository lugares, NotificacionOptions options, ILogger<NotificacionService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la lista de lugares", async () =>
            {
                var propios = await lugares.ListarDeCuentaAsync(JwtTokenService.CuentaIdFromPrincipal(principal), cancellationToken);
                return Results.Ok(new { data = new { items = propios.Select(LugarDto), maximo = options.MaxLugaresPorCuenta }, meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaCuentaPolicy);

        app.MapPost("/api/lugares", (LugarRequest? body, ClaimsPrincipal principal, ILugarRepository lugares, IH3Indexer h3, NotificacionOptions options, TimeProvider time, ILogger<NotificacionService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el alta del lugar", async () =>
            {
                var nombre = body?.Nombre?.Trim();
                if (string.IsNullOrEmpty(nombre) || nombre.Length > NotificacionOptions.MaxNombreLugar) return Problem(400, NombreInvalido);
                if (body!.Lat is not { } lat || body.Lon is not { } lon || !double.IsFinite(lat) || !double.IsFinite(lon) || lat is < -90 or > 90 || lon is < -180 or > 180)
                    return Problem(400, UbicacionInvalida);
                if (h3.Cell(lat, lon, IncidenteOptions.CeldaH3Resolucion) is not { } celda) return Problem(400, UbicacionInvalida);
                var idCuenta = JwtTokenService.CuentaIdFromPrincipal(principal);
                var lugar = new LugarGuardado(Guid.NewGuid(), idCuenta, nombre, lat, lon, unchecked((long)celda), body.RecibirAvisos ?? true, time.GetUtcNow());
                if (!await lugares.AgregarAsync(lugar, options.MaxLugaresPorCuenta, cancellationToken))
                    return Problem(409, $"Ya guardaste {options.MaxLugaresPorCuenta} lugares, el máximo. Borrá uno para guardar otro.");
                return Results.Created("/api/lugares", new { data = LugarDto(lugar), meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaCuentaPolicy)
            .RequireRateLimiting(AccountRateLimits.PorCuenta);

        app.MapDelete("/api/lugares/{id:guid}", (Guid id, ClaimsPrincipal principal, ILugarRepository lugares, ILogger<NotificacionService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la baja del lugar", async () =>
                await lugares.EliminarAsync(JwtTokenService.CuentaIdFromPrincipal(principal), id, cancellationToken)
                    ? Results.NoContent()
                    : Problem(404, "El lugar no existe.")))
            .RequireAuthorization(ApiAuthentication.AlertaCuentaPolicy);

        app.MapPatch("/api/lugares/{id:guid}", (Guid id, LugarRequest? body, ClaimsPrincipal principal, ILugarRepository lugares, ILogger<NotificacionService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el cambio del lugar", async () =>
            {
                // Same rules as POST for the name; the point (and so its H3 cell and the id) never changes.
                if (body?.Lat is not null || body?.Lon is not null) return Problem(400, UbicacionFija);
                if (body?.Nombre is null && body?.RecibirAvisos is null) return Problem(400, SinCambios);
                string? nombre = null;
                if (body.Nombre is not null)
                {
                    nombre = body.Nombre.Trim();
                    if (nombre.Length == 0 || nombre.Length > NotificacionOptions.MaxNombreLugar) return Problem(400, NombreInvalido);
                }
                var lugar = await lugares.ActualizarAsync(JwtTokenService.CuentaIdFromPrincipal(principal), id, nombre, body.RecibirAvisos, cancellationToken);
                return lugar is null ? Problem(404, "El lugar no existe.") : Results.Ok(new { data = LugarDto(lugar), meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaCuentaPolicy)
            .RequireRateLimiting(AccountRateLimits.PorCuenta);

        // ---- Dispositivos push ----

        app.MapPost("/api/push/dispositivos", (DispositivoRequest? body, ClaimsPrincipal principal, IDispositivoPushRepository dispositivos, TimeProvider time, ILogger<NotificacionService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "el registro del dispositivo", async () =>
            {
                var token = body?.Token?.Trim();
                if (string.IsNullOrEmpty(token)) return Problem(400, TokenFaltante);
                if (token.Length > MaxToken || token.Any(char.IsControl)) return Problem(400, TokenInvalido);
                var plataforma = body!.Plataforma is null ? PlataformasPush.Android : PlataformasPush.Normalizar(body.Plataforma);
                if (plataforma is null) return Problem(400, PlataformaInvalida);
                var (dispositivo, creado) = await dispositivos.RegistrarAsync(JwtTokenService.CuentaIdFromPrincipal(principal), token, plataforma, body.AvisosPendientes == true, time.GetUtcNow(), cancellationToken);
                var respuesta = new { data = DispositivoDto(dispositivo), meta = new { } };
                return creado ? Results.Created($"/api/push/dispositivos/{dispositivo.IdDispositivo}", respuesta) : Results.Ok(respuesta);
            }))
            .RequireAuthorization(ApiAuthentication.AlertaCuentaPolicy)
            .RequireRateLimiting(AccountRateLimits.PorCuenta);

        app.MapDelete("/api/push/dispositivos/{id:guid}", (Guid id, ClaimsPrincipal principal, IDispositivoPushRepository dispositivos, ILogger<NotificacionService> logger, CancellationToken cancellationToken) =>
            Seguro(logger, "la baja del dispositivo", async () =>
                await dispositivos.EliminarAsync(JwtTokenService.CuentaIdFromPrincipal(principal), id, cancellationToken)
                    ? Results.NoContent()
                    : Problem(404, "El dispositivo no existe.")))
            .RequireAuthorization(ApiAuthentication.AlertaCuentaPolicy);

        return app;
    }
}
