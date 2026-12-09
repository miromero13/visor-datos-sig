using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// T30: behind Traefik the API takes the client address and scheme from <c>X-Forwarded-For</c> / <c>X-Forwarded-Proto</c>
/// only when the direct peer is a configured proxy (<c>ForwardedHeaders:KnownProxies</c> or
/// <c>ForwardedHeaders:KnownNetworks</c>). Without configuration the headers are ignored (behavior before T30).
/// </summary>
public sealed class ProxyForwardedHeadersTests
{
    private const string Traefik = "172.18.0.2";

    private static Task<AlertaHost> Host(string? proxies = null, string? networks = null, int porIp = 2) => AlertaHost.StartAsync(configuration =>
    {
        if (proxies is not null) configuration["ForwardedHeaders:KnownProxies"] = proxies;
        if (networks is not null) configuration["ForwardedHeaders:KnownNetworks"] = networks;
        configuration["RateLimits:Login:MaxFallosPorUsuario"] = "50";
        configuration["RateLimits:Login:MaxFallosPorIp"] = porIp.ToString();
        configuration["RateLimits:Login:VentanaSegundos"] = "900";
    }, map: app => app.MapGet("/test/cliente", (HttpContext c) => Results.Ok(new
    {
        ip = c.Connection.RemoteIpAddress?.ToString(),
        scheme = c.Request.Scheme
    })));

    private static Task<HttpResponseMessage> Login(AlertaHost host, string login, string peer, string? forwardedFor, string? proto = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { login, password = "mal", rememberMe = false }) };
        request.Headers.Add(AlertaHost.TestRemoteIpHeader, peer);
        if (forwardedFor is not null) request.Headers.Add("X-Forwarded-For", forwardedFor);
        if (proto is not null) request.Headers.Add("X-Forwarded-Proto", proto);
        return host.Client.SendAsync(request);
    }

    private static async Task<(string? Ip, string? Scheme)> Cliente(AlertaHost host, string peer, string? forwardedFor, string? proto = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/test/cliente");
        request.Headers.Add(AlertaHost.TestRemoteIpHeader, peer);
        if (forwardedFor is not null) request.Headers.Add("X-Forwarded-For", forwardedFor);
        if (proto is not null) request.Headers.Add("X-Forwarded-Proto", proto);
        var body = await (await host.Client.SendAsync(request)).Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("ip").GetString(), body.GetProperty("scheme").GetString());
    }

    [Fact]
    public async Task A_spoofed_X_Forwarded_For_from_an_untrusted_peer_is_ignored_and_the_peer_is_throttled()
    {
        await using var host = await Host(proxies: Traefik);

        // The attacker rotates X-Forwarded-For, but it does not come through the proxy: both failures count for 10.9.9.9.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(host, "a", "10.9.9.9", "203.0.113.1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(host, "b", "10.9.9.9", "203.0.113.2")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(host, "c", "10.9.9.9", "203.0.113.3")).StatusCode);

        Assert.Equal(("10.9.9.9", "http"), await Cliente(host, "10.9.9.9", "203.0.113.4", "https"));
    }

    [Fact]
    public async Task Through_a_trusted_proxy_each_client_address_has_its_own_counter_and_the_scheme_is_https()
    {
        await using var host = await Host(proxies: Traefik);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(host, "a", Traefik, "203.0.113.1", "https")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(host, "b", Traefik, "203.0.113.1", "https")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(host, "c", Traefik, "203.0.113.1", "https")).StatusCode);
        // Another client behind the same proxy is not locked by the first one.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(host, "d", Traefik, "203.0.113.2", "https")).StatusCode);

        Assert.Equal(("203.0.113.7", "https"), await Cliente(host, Traefik, "203.0.113.7", "https"));
        // Traefik appends the real peer: a value forged by the client on the left is not used.
        Assert.Equal(("203.0.113.8", "https"), await Cliente(host, Traefik, "198.51.100.66, 203.0.113.8", "https"));
    }

    [Fact]
    public async Task A_peer_inside_a_configured_network_is_trusted()
    {
        await using var host = await Host(networks: "172.18.0.0/16, 10.0.1.0/24");

        Assert.Equal(("203.0.113.9", "https"), await Cliente(host, "172.18.5.40", "203.0.113.9", "https"));
        Assert.Equal(("203.0.113.9", "https"), await Cliente(host, "10.0.1.200", "203.0.113.9", "https"));
        Assert.Equal(("10.0.2.1", "http"), await Cliente(host, "10.0.2.1", "203.0.113.9", "https"));
    }

    [Fact]
    public async Task Without_configuration_the_headers_are_ignored_even_from_loopback()
    {
        await using var host = await Host();

        Assert.Equal(("127.0.0.1", "http"), await Cliente(host, "127.0.0.1", "203.0.113.1", "https"));
        Assert.Equal(("10.0.0.5", "http"), await Cliente(host, "10.0.0.5", "203.0.113.1", "https"));
    }

    [Theory]
    [InlineData("ForwardedHeaders:KnownProxies", "traefik")]
    [InlineData("ForwardedHeaders:KnownNetworks", "172.18.0.0")]
    [InlineData("ForwardedHeaders:KnownNetworks", "172.18.0.0/99")]
    public void An_invalid_entry_stops_the_startup_with_the_key_name(string key, string value)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }).Build();
        var error = Assert.Throws<InvalidOperationException>(() => ProxyForwardedHeaders.Read(configuration));
        Assert.Contains(key.Replace(":", "__"), error.Message);
        Assert.Contains(value, error.Message);
    }
}
