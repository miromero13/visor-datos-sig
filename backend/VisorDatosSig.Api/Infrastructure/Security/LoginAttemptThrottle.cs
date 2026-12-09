using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VisorDatosSig.Api;

/// <summary>
/// Brute-force protection for local (water module) credential checks: <c>POST /api/auth/login</c>,
/// <c>POST /api/auth/alerta/local</c> and <c>POST /api/cuentas/yo/vincular-local</c> share one counter.
/// Failed checks are counted in a fixed window per normalized login (trimmed, case-insensitive) and per client IP
/// (<c>Connection.RemoteIpAddress</c>). When either key reaches its limit, the endpoints answer 429 with
/// <c>Retry-After</c> until the window ends, without checking the password. A successful check resets the counter of
/// its login only; the IP counter keeps running, so a valid account cannot be used to reset an attacker's address.
/// Configuration: <c>RateLimits:Login:MaxFallosPorUsuario</c> (5), <c>RateLimits:Login:MaxFallosPorIp</c> (20),
/// <c>RateLimits:Login:VentanaSegundos</c> (900). In-memory, per API instance.
/// Behind Traefik, RemoteIpAddress is the client only when the proxy is configured as trusted
/// (<c>ForwardedHeaders:KnownProxies</c>/<c>KnownNetworks</c>, <see cref="ProxyForwardedHeaders"/>); otherwise it is the proxy.
/// </summary>
public sealed class LoginAttemptThrottle(IConfiguration configuration, TimeProvider time)
{
    public const string ThrottledDetail = "Demasiados intentos fallidos de inicio de sesión. Esperá unos minutos y volvé a intentar.";

    private readonly int maxPorUsuario = ReadPositive(configuration, "RateLimits:Login:MaxFallosPorUsuario", 5);
    private readonly int maxPorIp = ReadPositive(configuration, "RateLimits:Login:MaxFallosPorIp", 20);
    private readonly TimeSpan window = TimeSpan.FromSeconds(ReadPositive(configuration, "RateLimits:Login:VentanaSegundos", 900));
    private readonly Dictionary<string, (int Fallos, DateTimeOffset Fin)> counters = new(StringComparer.Ordinal);
    private readonly object sync = new();

    public static string NormalizeLogin(string login) => login.Trim().ToLowerInvariant();

    private static string LoginKey(string login) => "login:" + NormalizeLogin(login);
    private static string IpKey(IPAddress? ip) => "ip:" + (ip?.IsIPv4MappedToIPv6 == true ? ip.MapToIPv4() : ip)?.ToString();

    /// <summary>The 429 answer when the login or the client address is locked; null when the attempt may proceed.</summary>
    public IResult? Rejection(HttpContext context, string login)
    {
        var now = time.GetUtcNow();
        DateTimeOffset? until = null;
        lock (sync)
        {
            foreach (var (key, limit) in new[] { (LoginKey(login), maxPorUsuario), (IpKey(context.Connection.RemoteIpAddress), maxPorIp) })
                if (counters.TryGetValue(key, out var entry) && entry.Fin > now && entry.Fallos >= limit && (until is null || entry.Fin > until))
                    until = entry.Fin;
        }
        if (until is null) return null;
        context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling((until.Value - now).TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        return Results.Problem(statusCode: StatusCodes.Status429TooManyRequests, title: "Too Many Requests", detail: ThrottledDetail);
    }

    public void RecordFailure(HttpContext context, string login)
    {
        var now = time.GetUtcNow();
        lock (sync)
        {
            if (counters.Count > 10_000) foreach (var expired in counters.Where(c => c.Value.Fin <= now).Select(c => c.Key).ToList()) counters.Remove(expired);
            foreach (var key in new[] { LoginKey(login), IpKey(context.Connection.RemoteIpAddress) })
                counters[key] = counters.TryGetValue(key, out var entry) && entry.Fin > now ? (entry.Fallos + 1, entry.Fin) : (1, now + window);
        }
    }

    public void RecordSuccess(string login)
    {
        lock (sync) counters.Remove(LoginKey(login));
    }

    private static int ReadPositive(IConfiguration configuration, string key, int fallback) =>
        int.TryParse(configuration[key], out var value) && value > 0 ? value : fallback;
}

public static class LoginAttemptThrottleRegistration
{
    public static IServiceCollection AddLoginAttemptThrottle(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<LoginAttemptThrottle>();
        return services;
    }
}
