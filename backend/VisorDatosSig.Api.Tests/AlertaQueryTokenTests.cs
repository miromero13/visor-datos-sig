using System.Net;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// PRESERVE (T12): the Alerta scheme reads <c>?access_token=</c> only for the hub <c>/hubs/operacion</c>; every other
/// Alerta endpoint keeps accepting only the Bearer header or the <c>alerta-crucena.access</c> cookie.
/// </summary>
public sealed class AlertaQueryTokenTests
{
    [Fact]
    public async Task A_query_access_token_does_not_authenticate_regular_alerta_endpoints()
    {
        await using var host = await AlertaHost.StartAsync();
        var (token, _, _) = await host.SignInAsync();

        var porQuery = await host.Send(HttpMethod.Get, "/api/cuentas/yo?access_token=" + Uri.EscapeDataString(token));
        Assert.Equal(HttpStatusCode.Unauthorized, porQuery.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, "/api/cuentas/yo", token)).StatusCode);
    }
}
