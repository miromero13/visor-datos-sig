using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// T30: the SignalR hub accepts the session as <c>?access_token=</c>. No application log line may contain it: the ASP.NET
/// Core request lines (<c>Microsoft.AspNetCore.Hosting.Diagnostics</c>, which include the query string) are cut below
/// Warning even when the configured level is Trace, and the API writes its own request line with the path only.
/// </summary>
public sealed class RegistroSolicitudesTests
{
    private const string Secreto = "eyJTOKENDEPRUEBA.no-debe-aparecer.en-el-log";

    private static Task<IncidentesHost> Host(CapturedLogs logs) => IncidentesHost.StartAsync(
        settings: new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Default"] = "Trace",
            ["Logging:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics"] = "Trace"
        },
        extra: (s, _) => s.AddSingleton<ILoggerProvider>(logs));

    [Fact]
    public async Task The_hub_access_token_never_reaches_the_logs()
    {
        var logs = new CapturedLogs();
        await using var host = await Host(logs);
        var (equipo, _) = await host.ConRoles(RolesAlerta.Validador);

        var negociacion = await host.Host.Send(HttpMethod.Post, "/hubs/operacion/negotiate?negotiateVersion=1&access_token=" + Uri.EscapeDataString(equipo));
        Assert.Equal(HttpStatusCode.OK, negociacion.StatusCode);
        var invalida = await host.Host.Send(HttpMethod.Post, "/hubs/operacion/negotiate?negotiateVersion=1&access_token=" + Secreto);
        Assert.Equal(HttpStatusCode.Unauthorized, invalida.StatusCode);
        await Task.Delay(100);

        Assert.DoesNotContain(equipo, logs.Output);
        Assert.DoesNotContain(Secreto, logs.Output);
        Assert.DoesNotContain("access_token", logs.Output);
        // The API's own request line: method, path (no query), status and duration.
        Assert.Contains(logs.Messages, m => m.StartsWith("HTTP POST /hubs/operacion/negotiate respondió 200", StringComparison.Ordinal));
        Assert.Contains(logs.Messages, m => m.StartsWith("HTTP POST /hubs/operacion/negotiate respondió 401", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Other_requests_are_logged_without_their_query_string()
    {
        var logs = new CapturedLogs();
        await using var host = await Host(logs);

        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, "/api/public/incidentes?categoria=AguaDrenaje&marca=valor-privado")).StatusCode);
        await Task.Delay(100);

        Assert.Contains(logs.Messages, m => m.StartsWith("HTTP GET /api/public/incidentes respondió 200 en ", StringComparison.Ordinal));
        Assert.DoesNotContain("valor-privado", logs.Output);
    }
}
