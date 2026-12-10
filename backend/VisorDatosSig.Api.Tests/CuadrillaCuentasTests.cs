using System.Net;
using System.Text.Json;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// <c>GET /api/cuadrillas/cuentas</c> (T23): the crews a validator can assign an order to. Only active accounts that hold the
/// Cuadrilla role, with their id, name and number of open orders; no email or other personal data.
/// </summary>
public sealed class CuadrillaCuentasTests
{
    private const string Ruta = "/api/cuadrillas/cuentas";

    private static async Task<JsonElement[]> Items(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await CuadrillasHost.Data(response)).GetProperty("items").EnumerateArray().ToArray();
    }

    [Fact]
    public async Task Validators_and_administrators_see_only_active_crew_accounts_with_their_open_orders()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var store = host.Host.Store;
        var zoe = store.Add("Zoe Cuadrilla", "zoe@example.com", roles: [RolesAlerta.Cuadrilla]);
        var ana = store.Add("Ana Cuadrilla", "ana@example.com", roles: [RolesAlerta.Cuadrilla, RolesAlerta.Validador]);
        store.Add("Suspendida", "susp@example.com", estado: EstadosCuenta.Suspendida, roles: [RolesAlerta.Cuadrilla]);
        store.Add("Solo validador", "val@example.com", roles: [RolesAlerta.Validador]);
        store.Add("Solo admin", "adm@example.com", roles: [RolesAlerta.Administrador]);
        store.Add("Ciudadana", "ciu@example.com");
        var (eliminadaToken, _) = await host.Cuadrilla();
        Assert.Equal(HttpStatusCode.NoContent, (await host.Host.Send(HttpMethod.Delete, "/api/cuentas/yo", eliminadaToken)).StatusCode);

        // Ana: two Asignada orders. Zoe: one Observada (still open) and one Cancelada (closed: does not count).
        await host.CrearOk(await host.IncidenteValidado(), ana.Id);
        await host.CrearOk(await host.IncidenteValidado(), ana.Id);
        var observada = await host.CrearOk(await host.IncidenteValidado(), zoe.Id);
        var cancelada = await host.CrearOk(await host.IncidenteValidado(), zoe.Id);
        Assert.Equal(HttpStatusCode.Created, (await host.Ejecutar(await host.Host.SignInAs(zoe), observada, "clave-1", resultado: "NoResuelto")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Post, $"/api/cuadrillas/ordenes/{cancelada}/cancelar", await host.Validador(), new { })).StatusCode);

        foreach (var rol in new[] { RolesAlerta.Validador, RolesAlerta.Administrador })
        {
            var (token, _) = await host.Incidentes.ConRoles(rol);
            var items = await Items(await host.Host.Send(HttpMethod.Get, Ruta, token));

            // Sorted by name; suspended, deleted and non-crew accounts are not listed.
            Assert.Equal([(ana.Id, "Ana Cuadrilla", 2), (zoe.Id, "Zoe Cuadrilla", 1)],
                items.Select(i => (i.GetProperty("idCuenta").GetGuid(), i.GetProperty("nombre").GetString(), i.GetProperty("ordenesAbiertas").GetInt32())).ToArray());
            // Minimal fields: no email or other personal data; codigo (T68, D10) is null until an administrator sets it.
            Assert.All(items, i => Assert.Equal(["idCuenta", "nombre", "ordenesAbiertas", "codigo"], i.EnumerateObject().Select(p => p.Name).ToArray()));
            Assert.All(items, i => Assert.Equal(System.Text.Json.JsonValueKind.Null, i.GetProperty("codigo").ValueKind));
        }
    }

    [Fact]
    public async Task A_crew_whose_role_was_removed_is_no_longer_listed()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (_, idCuadrilla) = await host.Cuadrilla();
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        Assert.Single(await Items(await host.Host.Send(HttpMethod.Get, Ruta, admin)));

        await host.Host.Store.SetRolesAsync(idCuadrilla, [RolesAlerta.Ciudadano], Guid.NewGuid(), DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Empty(await Items(await host.Host.Send(HttpMethod.Get, Ruta, admin)));
    }

    [Fact]
    public async Task Citizens_and_crews_cannot_list_crew_accounts()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (cuadrilla, _) = await host.Cuadrilla();
        var (ciudadano, _) = await host.Incidentes.Ciudadano();

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Get, Ruta, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Get, Ruta, ciudadano)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Get, Ruta, cuadrilla)).StatusCode);
    }
}
