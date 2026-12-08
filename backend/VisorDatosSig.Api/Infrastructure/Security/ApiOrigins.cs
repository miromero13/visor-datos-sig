using System.Net;

namespace VisorDatosSig.Api;

/// <summary>
/// Browser origins trusted with credentials. Production trusts only <c>CORS_ALLOWED_ORIGINS</c> (comma-separated,
/// e.g. <c>https://alerta.devhooh.com</c>); Development additionally trusts local web servers on localhost/127.0.0.1.
/// The same list drives CORS, the cookie SameSite decision and the cross-site request guard.
/// </summary>
public sealed class ApiOrigins
{
    public const string CorsPolicy = "ApiCors";
    private static readonly HashSet<string> SecondLevelLabels = ["com", "net", "org", "gob", "gov", "edu", "co", "ac", "mil", "nom"];
    private readonly HashSet<string> configured;
    private readonly bool development;

    private ApiOrigins(HashSet<string> configured, bool development)
    {
        this.configured = configured;
        this.development = development;
    }

    public static ApiOrigins From(IConfiguration configuration, IHostEnvironment environment)
    {
        var configured = (configuration["CORS_ALLOWED_ORIGINS"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Normalize)
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new ApiOrigins(configured, environment.IsDevelopment());
    }

    /// <summary>Returns <c>scheme://host[:port]</c> for an absolute http(s) URL, or null.</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        return $"{uri.Scheme}://{uri.Authority}".ToLowerInvariant();
    }

    public bool IsAllowed(string? origin)
    {
        var normalized = Normalize(origin);
        if (normalized is null) return false;
        if (configured.Contains(normalized)) return true;
        return development && IsLoopback(new Uri(normalized).Host);
    }

    /// <summary>Allowed by configuration, or the API's own origin (same host as the request).</summary>
    public bool IsTrusted(string? origin, HttpRequest request)
    {
        var normalized = Normalize(origin);
        if (normalized is null) return false;
        return IsAllowed(normalized) || string.Equals(new Uri(normalized).Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the browser treats a request from <paramref name="origin"/> to <paramref name="host"/> as cross-site.</summary>
    public static bool IsCrossSite(string origin, string host) =>
        Normalize(origin) is { } normalized && !string.Equals(Site(new Uri(normalized).Host), Site(host), StringComparison.OrdinalIgnoreCase);

    // Registrable domain approximation (no public-suffix list): last two labels, or three for ccTLD second levels
    // such as gob.bo / com.bo. A wrong guess only ever chooses the stricter SameSite mode for a same-site pair.
    private static string Site(string host)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out _) || !host.Contains('.')) return host;
        var labels = host.TrimEnd('.').Split('.');
        var take = labels.Length >= 3 && labels[^1].Length == 2 && SecondLevelLabels.Contains(labels[^2]) ? 3 : 2;
        return string.Join('.', labels[^Math.Min(take, labels.Length)..]);
    }

    private static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "127.0.0.1" || host == "[::1]";
}

public static class ApiCorsExtensions
{
    public static IServiceCollection AddApiCors(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var origins = ApiOrigins.From(configuration, environment);
        services.AddSingleton(origins);
        services.AddCors(options => options.AddPolicy(ApiOrigins.CorsPolicy, policy => policy
            .SetIsOriginAllowed(origins.IsAllowed)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()
            .WithExposedHeaders("Content-Disposition")));
        return services;
    }
}
