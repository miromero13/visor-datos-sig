using System.Net;
using System.Text.Json;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary><c>GET /api/entidades/activas</c> (T12c): the entities a validator can derive to, without admin fields.</summary>
public sealed class EntidadesActivasTests
{
    private static async Task<int> Crear(IncidentesHost host, string admin, object body)
    {
        var response = await host.Host.Send(HttpMethod.Post, "/api/admin/entidades", admin, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await IncidentesHost.Data(response)).GetProperty("idEntidad").GetInt32();
    }

    [Fact]
    public async Task Validators_list_only_active_entities_with_their_official_channel_and_nothing_else()
    {
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var verificada = await Crear(host, admin, new { nombre = "Entidad B", canalOficialUrl = "https://b.example.org", canalOficialTexto = "Web oficial", verificado = true, fuenteVerificacion = "Resolución de prueba" });
        await Crear(host, admin, new { nombre = "Entidad C", activa = false });
        var sinVerificar = await Crear(host, admin, new { nombre = "Entidad A" });

        var response = await host.Get(validador, "/api/entidades/activas");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await IncidentesHost.Data(response)).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal([sinVerificar, verificada], items.Select(i => i.GetProperty("idEntidad").GetInt32()));
        Assert.All(items, i => Assert.Equal(["canalOficialTexto", "canalOficialUrl", "idEntidad", "nombre", "verificado"], i.EnumerateObject().Select(p => p.Name).Order()));
        Assert.Equal(("Entidad A", JsonValueKind.Null, JsonValueKind.Null, false),
            (items[0].GetProperty("nombre").GetString(), items[0].GetProperty("canalOficialUrl").ValueKind, items[0].GetProperty("canalOficialTexto").ValueKind, items[0].GetProperty("verificado").GetBoolean()));
        Assert.Equal(("Entidad B", "https://b.example.org", "Web oficial", true),
            (items[1].GetProperty("nombre").GetString(), items[1].GetProperty("canalOficialUrl").GetString(), items[1].GetProperty("canalOficialTexto").GetString(), items[1].GetProperty("verificado").GetBoolean()));
        Assert.Equal(HttpStatusCode.OK, (await host.Get(admin, "/api/entidades/activas")).StatusCode);
    }

    [Fact]
    public async Task Crews_citizens_and_anonymous_callers_cannot_list_entities()
    {
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        var (cuadrilla, _) = await host.ConRoles(RolesAlerta.Cuadrilla);
        var (ciudadano, _) = await host.Ciudadano();

        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(cuadrilla, "/api/entidades/activas")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(ciudadano, "/api/entidades/activas")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Get(null, "/api/entidades/activas")).StatusCode);
    }

    [Fact]
    public async Task The_admin_list_still_shows_every_entity_with_its_admin_fields_and_stays_admin_only()
    {
        await using var host = await IncidentesHost.StartAsync(grafo: null);
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        await Crear(host, admin, new { nombre = "Entidad A", verificado = true, fuenteVerificacion = "Fuente" });
        await Crear(host, admin, new { nombre = "Entidad C", activa = false });

        var items = (await IncidentesHost.Data(await host.Get(admin, "/api/admin/entidades"))).GetProperty("items").EnumerateArray().ToArray();

        Assert.Equal(["Entidad A", "Entidad C"], items.Select(i => i.GetProperty("nombre").GetString()));
        Assert.Equal(("Fuente", false), (items[0].GetProperty("fuenteVerificacion").GetString(), items[1].GetProperty("activa").GetBoolean()));
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(validador, "/api/admin/entidades")).StatusCode);
    }
}
