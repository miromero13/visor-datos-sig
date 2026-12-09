using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// T30: every anonymous <c>/api/public/*</c> endpoint has a per-IP limit (<c>RateLimits:Publico:PermitLimit</c> requests
/// per <c>RateLimits:Publico:WindowSeconds</c>). Over the limit: 429, <c>Retry-After</c> and the fixed message; other
/// addresses keep working.
/// </summary>
public sealed class LimitePublicoPorIpTests
{
    private static readonly Dictionary<string, string?> Limite = new()
    {
        ["RateLimits:Publico:PermitLimit"] = "2",
        ["RateLimits:Publico:WindowSeconds"] = "600"
    };

    private static async Task AssertLimitado(AlertaHost host, string path)
    {
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, path, remoteIp: "203.0.113.10")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, path, remoteIp: "203.0.113.10")).StatusCode);

        var limitada = await host.Send(HttpMethod.Get, path, remoteIp: "203.0.113.10");
        Assert.Equal(HttpStatusCode.TooManyRequests, limitada.StatusCode);
        Assert.Equal(AccountRateLimits.RejectedDetail, await AlertaHost.Detail(limitada));
        Assert.True(limitada.Headers.RetryAfter?.Delta > TimeSpan.Zero);

        // Another client address has its own budget.
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, path, remoteIp: "203.0.113.11")).StatusCode);
    }

    [Theory]
    [InlineData("/api/public/incidentes")]
    [InlineData("/api/public/tipos-incidente")]
    public async Task Public_incident_endpoints_are_limited_per_IP(string path)
    {
        await using var host = await IncidentesHost.StartAsync(settings: Limite);
        await AssertLimitado(host.Host, path);
    }

    [Theory]
    [InlineData("/api/public/servicios")]
    [InlineData("/api/public/accesibilidad?servicio=Hospital")]
    public async Task Public_analysis_endpoints_are_limited_per_IP(string path)
    {
        await using var host = await AnalisisHost.StartAsync(settings: Limite);
        await AssertLimitado(host.Host, path);
    }

    [Fact]
    public async Task The_public_rain_alert_is_limited_per_IP()
    {
        await using var host = await CuadrillasHost.StartAsync(settings: Limite, services: s =>
        {
            var repo = new AlertaLluviaTests.InMemoryAlertaLluvia();
            s.AddSingleton<IOpenMeteoClient>(new AlertaLluviaTests.FakeOpenMeteo());
            s.AddSingleton<IAlertaLluviaRepository>(repo);
            s.AddSingleton<IRedDrenajeRepository>(repo);
            s.AddSingleton<ISusceptibilidadRepository>(new AlertaLluviaTests.FakeSusceptibilidad([]));
            s.AddAlertaLluvia(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["AlertaLluvia:IntervaloSondeoSegundos"] = "0" }).Build());
        }, extraMap: app => app.MapAlertaLluvia());
        await AssertLimitado(host.Host, "/api/public/clima/alerta");
    }

    [Fact]
    public async Task Authenticated_endpoints_are_not_counted_in_the_public_budget()
    {
        await using var host = await IncidentesHost.StartAsync(settings: Limite);
        var (token, _) = await host.Ciudadano();
        for (var i = 0; i < 4; i++)
            Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, "/api/incidentes/mios", token, remoteIp: "203.0.113.20")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, "/api/public/tipos-incidente", remoteIp: "203.0.113.20")).StatusCode);
    }

    [Fact]
    public async Task Default_budget_is_documented_and_generous_for_shared_addresses()
    {
        await using var host = await IncidentesHost.StartAsync();
        for (var i = 0; i < 20; i++)
            Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, "/api/public/tipos-incidente", remoteIp: "203.0.113.30")).StatusCode);
        var body = await (await host.Host.Send(HttpMethod.Get, "/api/public/tipos-incidente", remoteIp: "203.0.113.30")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Object, body.ValueKind);
    }
}
