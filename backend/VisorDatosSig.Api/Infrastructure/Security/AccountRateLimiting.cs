using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace VisorDatosSig.Api;

/// <summary>
/// Per-account limits for Alerta Cruceña endpoints (§5.3: "los límites de envío se aplican por cuenta"). Endpoints opt in
/// with <c>.RequireRateLimiting(AccountRateLimits.PorCuenta)</c>. The partition is the account id of the Alerta principal,
/// so <c>app.UseRateLimiter()</c> must run after <c>UseAuthorization()</c> (which sets the principal of the endpoint's
/// scheme). Requests without an account are not limited by this policy.
/// Configuration: <c>RateLimits:PorCuenta:PermitLimit</c> (default 30) requests per
/// <c>RateLimits:PorCuenta:WindowSeconds</c> (default 60), fixed window, no queue.
/// Later endpoints that need their own budget add a policy with <see cref="AddPorCuentaPolicy"/>.
/// </summary>
public static class AccountRateLimits
{
    public const string PorCuenta = "por-cuenta";
    /// <summary>
    /// Anonymous <c>/api/public/*</c> endpoints (T30): fixed window per client IP (<c>Connection.RemoteIpAddress</c>, the real
    /// client behind a trusted proxy, see <see cref="ProxyForwardedHeaders"/>). <c>RateLimits:Publico:PermitLimit</c> (300)
    /// requests per <c>RateLimits:Publico:WindowSeconds</c> (60). Generous on purpose: at the fair many phones share one
    /// address. Starting values, configurable, not measured.
    /// </summary>
    public const string PublicoPorIp = "publico-por-ip";
    public const string RejectedDetail = "Hiciste demasiadas solicitudes seguidas. Esperá un momento y volvé a intentar.";

    public static IServiceCollection AddAccountRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var permit = ReadPositive(configuration, "RateLimits:PorCuenta:PermitLimit", 30);
        var window = TimeSpan.FromSeconds(ReadPositive(configuration, "RateLimits:PorCuenta:WindowSeconds", 60));
        services.AddLoginAttemptThrottle();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                await Results.Problem(statusCode: StatusCodes.Status429TooManyRequests, title: "Too Many Requests", detail: RejectedDetail).ExecuteAsync(context.HttpContext);
            };
            options.AddPorCuentaPolicy(PorCuenta, permit, window);
            options.AddPorIpPolicy(PublicoPorIp,
                ReadPositive(configuration, "RateLimits:Publico:PermitLimit", 300),
                TimeSpan.FromSeconds(ReadPositive(configuration, "RateLimits:Publico:WindowSeconds", 60)));
        });
        return services;
    }

    public static RateLimiterOptions AddPorCuentaPolicy(this RateLimiterOptions options, string policyName, int permitLimit, TimeSpan window)
    {
        options.AddPolicy(policyName, context => PartitionKey(context.User) is { } key
            ? RateLimitPartition.GetFixedWindowLimiter(policyName + "|" + key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = window,
                QueueLimit = 0,
                AutoReplenishment = true
            })
            : RateLimitPartition.GetNoLimiter("sin-cuenta"));
        return options;
    }

    /// <summary>Fixed window per client IP address (IPv4-mapped IPv6 counted as IPv4); a request without address shares one bucket.</summary>
    public static RateLimiterOptions AddPorIpPolicy(this RateLimiterOptions options, string policyName, int permitLimit, TimeSpan window)
    {
        options.AddPolicy(policyName, context =>
        {
            var ip = context.Connection.RemoteIpAddress;
            var key = (ip?.IsIPv4MappedToIPv6 == true ? ip.MapToIPv4() : ip)?.ToString() ?? "sin-ip";
            return RateLimitPartition.GetFixedWindowLimiter(policyName + "|" + key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = window,
                QueueLimit = 0,
                AutoReplenishment = true
            });
        });
        return options;
    }

    /// <summary><c>cuenta:{id}</c> for an authenticated Alerta account, otherwise null.</summary>
    public static string? PartitionKey(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true &&
        user.FindFirstValue(JwtTokenService.PrincipalTypeClaim) == JwtTokenService.CuentaPrincipalType &&
        Guid.TryParse(user.FindFirstValue(JwtRegisteredClaimNames.Sub), out var id)
            ? SessionRegistry.CuentaSubject(id)
            : null;

    private static int ReadPositive(IConfiguration configuration, string key, int fallback) =>
        int.TryParse(configuration[key], out var value) && value > 0 ? value : fallback;
}
