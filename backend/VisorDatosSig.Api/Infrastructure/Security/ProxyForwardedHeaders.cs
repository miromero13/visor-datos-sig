using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace VisorDatosSig.Api;

/// <summary>
/// Client address and scheme behind the reverse proxy (Traefik in Coolify, T30). <c>X-Forwarded-For</c> and
/// <c>X-Forwarded-Proto</c> are applied only when the direct peer is one of <c>ForwardedHeaders:KnownProxies</c>
/// (IP addresses) or inside <c>ForwardedHeaders:KnownNetworks</c> (CIDR), both lists separated by commas; then
/// <c>Connection.RemoteIpAddress</c> is the client seen by the proxy, so <see cref="LoginAttemptThrottle"/>, the per-IP
/// limits and the logs use it. <c>ForwardedHeaders:ForwardLimit</c> (1) is the number of proxies in front of the API.
/// Nothing configured: the middleware is not added and the headers are ignored, as before (the ASP.NET Core default of
/// trusting loopback is not used). An invalid entry stops the startup with the key name.
/// </summary>
public static class ProxyForwardedHeaders
{
    public const string ProxiesKey = "ForwardedHeaders:KnownProxies";
    public const string NetworksKey = "ForwardedHeaders:KnownNetworks";
    public const string ForwardLimitKey = "ForwardedHeaders:ForwardLimit";

    /// <summary>The options for the configured proxies, or null when none is configured.</summary>
    public static ForwardedHeadersOptions? Read(IConfiguration configuration)
    {
        var proxies = Lista(configuration[ProxiesKey]);
        var networks = Lista(configuration[NetworksKey]);
        if (proxies.Length == 0 && networks.Length == 0) return null;

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = int.TryParse(configuration[ForwardLimitKey], out var limit) && limit is > 0 and <= 10 ? limit : 1
        };
        // Drop the framework default (loopback): only what the operator configured is trusted.
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var proxy in proxies)
        {
            if (!IPAddress.TryParse(proxy, out var address)) throw Invalida(ProxiesKey, proxy, "una dirección IP");
            options.KnownProxies.Add(address);
        }
        foreach (var network in networks)
        {
            if (!network.Contains('/') || !System.Net.IPNetwork.TryParse(network, out var parsed)) throw Invalida(NetworksKey, network, "una red CIDR (por ejemplo 10.0.1.0/24)");
            options.KnownIPNetworks.Add(parsed);
        }
        return options;
    }

    /// <summary>Registers the options read from configuration (validated at startup).</summary>
    public static IServiceCollection AddProxyForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(new ProxiesConfiables(Read(configuration)));
        return services;
    }

    /// <summary>Applies the forwarded headers of trusted proxies; must run before CORS, authentication and rate limiting.</summary>
    public static IApplicationBuilder UseProxyForwardedHeaders(this IApplicationBuilder app)
    {
        var options = app.ApplicationServices.GetService<ProxiesConfiables>()?.Options;
        return options is null ? app : app.UseForwardedHeaders(options);
    }

    private static string[] Lista(string? valor) =>
        (valor ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static InvalidOperationException Invalida(string key, string valor, string esperado) =>
        new($"{key.Replace(":", "__", StringComparison.Ordinal)}: «{valor}» no es {esperado}.");

    private sealed record ProxiesConfiables(ForwardedHeadersOptions? Options);
}
