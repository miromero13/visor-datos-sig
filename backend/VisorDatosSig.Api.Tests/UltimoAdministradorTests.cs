using System.Net;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Last-administrator guard (T10b): no change may leave zero active Administrador accounts, whoever makes it.</summary>
public sealed class UltimoAdministradorTests
{
    private const string LastAdmin = "No puede quedar Alerta Cruceña sin una persona administradora activa. Asigná el rol Administrador a otra cuenta antes de quitarlo.";
    private const string LastAdminDeletion = "Sos la única persona administradora activa. Asigná el rol Administrador a otra cuenta antes de eliminar la tuya.";

    [Fact]
    public async Task Removing_the_role_from_the_last_active_administrator_is_a_conflict_even_for_another_caller()
    {
        await using var host = await AlertaHost.StartAsync();
        var caller = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Administrador]);
        var target = host.Store.Add("Bruno", "bruno@example.com", roles: [RolesAlerta.Ciudadano, RolesAlerta.Administrador]);
        var token = await host.SignInAs(caller);
        // The caller's account is suspended while its session is still valid: Bruno is the only active administrator.
        host.Store.Cuentas[caller.Id] = host.Store.Cuentas[caller.Id] with { Estado = EstadosCuenta.Suspendida };

        var response = await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{target.Id}/roles", bearer: token, json: new { roles = new[] { "Ciudadano" } });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(LastAdmin, await AlertaHost.Detail(response));
        Assert.Equal(["Ciudadano", "Administrador"], host.Store.Cuentas[target.Id].Roles);
        Assert.Empty(host.Store.HistorialDe(target.Id));
    }

    [Fact]
    public async Task Removing_an_administrator_while_another_active_one_remains_is_allowed()
    {
        await using var host = await AlertaHost.StartAsync();
        var caller = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Administrador]);
        var target = host.Store.Add("Bruno", "bruno@example.com", roles: [RolesAlerta.Ciudadano, RolesAlerta.Administrador]);
        var token = await host.SignInAs(caller);

        var response = await host.Send(HttpMethod.Put, $"/api/admin/cuentas/{target.Id}/roles", bearer: token, json: new { roles = new[] { "Ciudadano" } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Ciudadano"], host.Store.Cuentas[target.Id].Roles);
    }

    [Fact]
    public async Task The_last_active_administrator_cannot_delete_their_account_and_nothing_is_deleted()
    {
        await using var host = await AlertaHost.StartAsync();
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Ciudadano, RolesAlerta.Administrador]);
        host.Store.Add("Suspendida", "s@example.com", estado: EstadosCuenta.Suspendida, roles: [RolesAlerta.Administrador]);
        host.Store.AddOwnedData(admin.Id);
        var token = await host.SignInAs(admin);

        var response = await host.Send(HttpMethod.Delete, "/api/cuentas/yo", bearer: token);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(LastAdminDeletion, await AlertaHost.Detail(response));
        Assert.Equal(EstadosCuenta.Activa, host.Store.Cuentas[admin.Id].Estado);
        Assert.Equal(["Ciudadano", "Administrador"], host.Store.Cuentas[admin.Id].Roles);
        Assert.Equal(2, host.Store.Lugares.Count(l => l.Cuenta == admin.Id));
        Assert.Empty(host.Spy.Calls);
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, "/api/cuentas/yo", bearer: token)).StatusCode);
    }

    [Fact]
    public async Task An_administrator_deletes_their_account_when_another_active_administrator_remains()
    {
        await using var host = await AlertaHost.StartAsync();
        var admin = host.Store.Add("Ilse", "ilse@example.com", roles: [RolesAlerta.Administrador]);
        host.Store.Add("Bruno", "bruno@example.com", roles: [RolesAlerta.Administrador]);
        var token = await host.SignInAs(admin);

        Assert.Equal(HttpStatusCode.NoContent, (await host.Send(HttpMethod.Delete, "/api/cuentas/yo", bearer: token)).StatusCode);
        Assert.Equal(EstadosCuenta.Eliminada, host.Store.Cuentas[admin.Id].Estado);
    }
}
