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
