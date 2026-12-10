using System.Globalization;
using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VisorDatosSig.Api;

/// <summary>Body of <c>POST /api/cuadrillas/posicion</c> (C7). Any other field (for example an account id) is ignored.</summary>
public sealed record PosicionCuadrillaRequest(
    double? Lat,
    double? Lon,
    double? PrecisionM,
    double? RumboGrados,
    double? VelocidadMs,
    string? FechaDispositivo,
    int? EjecucionesEnCola,
    string? Turno);

/// <summary>
/// Crew GPS API (contract C7, decision D1): <c>POST /api/cuadrillas/posicion</c> (only the Cuadrilla role; the account
/// comes from the token) and <c>GET /api/cuadrillas/en-turno</c> (Validador, Administrador). Registered by
/// <see cref="CuadrillaEndpoints.AddAlertaCuadrillas"/> and <see cref="CuadrillaEndpoints.MapAlertaCuadrillas"/>.
/// See <c>backend/docs/cuadrillas-posicion.md</c>.
/// </summary>
public static class PosicionCuadrillaEndpoints
{
    public const string CoordenadasInvalidas = "Indicá lat (entre -90 y 90) y lon (entre -180 y 180).";
    public const string MedidasInvalidas = "precisionM y velocidadMs, si van, son números desde 0; rumboGrados, de 0 a menos de 360.";
    public const string FechaAdelantada = "fechaDispositivo está más de 5 minutos adelantada respecto del servidor: revisá la hora del teléfono.";
    public const string ColaInvalida = "Indicá ejecucionesEnCola: un entero desde 0.";
    public const string TurnoInvalido = "Indicá turno: activo o fin.";

    internal static IServiceCollection AddPosicionesCuadrilla(this IServiceCollection services)
    {
        services.TryAddSingleton(sp => PosicionCuadrillaOptions.From(sp.GetRequiredService<IConfiguration>()));
        // SQL Server storage (script 24). Tests register an in-memory implementation before calling AddAlertaCuadrillas.
        services.TryAddSingleton<IPosicionCuadrillaRepository, SqlPosicionCuadrillaRepository>();
        services.TryAddSingleton<PosicionCuadrillaService>();
        services.AddHostedService<PosicionesCuadrillaPurgaHostedService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICuentaDatosEliminables, PosicionesDeCuenta>());
        return services;
    }

    private static bool Medida(double? valor, double min, double maxExclusivo) =>
        valor is not { } v || (double.IsFinite(v) && v >= min && v < maxExclusivo);

    internal static IEndpointRouteBuilder MapPosicionesCuadrilla(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/cuadrillas/posicion", (PosicionCuadrillaRequest? body, ClaimsPrincipal principal, PosicionCuadrillaService servicio, TimeProvider time, ILogger<PosicionCuadrillaService> logger, CancellationToken cancellationToken) =>
            CuadrillaEndpoints.Seguro(logger, "la posición de la cuadrilla", async () =>
            {
                if (body?.Lat is not { } lat || body.Lon is not { } lon || !double.IsFinite(lat) || !double.IsFinite(lon) || lat is < -90 or > 90 || lon is < -180 or > 180)
                    return CuadrillaEndpoints.Problem(400, CoordenadasInvalidas);
                if (!Medida(body.PrecisionM, 0, double.MaxValue) || !Medida(body.VelocidadMs, 0, double.MaxValue) || !Medida(body.RumboGrados, 0, 360))
                    return CuadrillaEndpoints.Problem(400, MedidasInvalidas);
                // The offset is required: a device time without zone cannot be placed in time.
                if (string.IsNullOrWhiteSpace(body.FechaDispositivo) || !CuadrillaEndpoints.TieneZona(body.FechaDispositivo) ||
                    !DateTimeOffset.TryParse(body.FechaDispositivo, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fechaDispositivo))
                    return CuadrillaEndpoints.Problem(400, CuadrillaEndpoints.FechaInvalida);
                var ahora = time.GetUtcNow();
                if (fechaDispositivo - ahora > PosicionCuadrillaOptions.DesfaseMaximo) return CuadrillaEndpoints.Problem(400, FechaAdelantada);
                if (body.EjecucionesEnCola is not { } cola || cola < 0) return CuadrillaEndpoints.Problem(400, ColaInvalida);
                if (TurnosCuadrilla.Normalizar(body.Turno) is not { } turno) return CuadrillaEndpoints.Problem(400, TurnoInvalido);

                var posicion = new PosicionCuadrilla(JwtTokenService.CuentaIdFromPrincipal(principal), lat, lon, body.PrecisionM, body.RumboGrados, body.VelocidadMs,
                    fechaDispositivo, ahora, cola, turno);
                // A point inside the 5 s throttle answers 204 too: the app does not retry it.
                await servicio.RegistrarAsync(posicion, cancellationToken);
                return Results.NoContent();
            }))
            .RequireAuthorization(ApiAuthentication.AlertaCuadrillaPolicy);

        app.MapGet("/api/cuadrillas/en-turno", (HttpContext context, PosicionCuadrillaService servicio, ILogger<PosicionCuadrillaService> logger, CancellationToken cancellationToken) =>
            CuadrillaEndpoints.Seguro(logger, "las cuadrillas en turno", async () =>
            {
                var items = await servicio.EnTurnoAsync(null, cancellationToken);
                context.Response.Headers.CacheControl = "private, no-store";
                return Results.Ok(new { data = new { items }, meta = new { } });
            }))
            .RequireAuthorization(ApiAuthentication.AlertaValidadorPolicy);

        return app;
    }
}
