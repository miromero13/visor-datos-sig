using System.Net;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary><c>PATCH /api/lugares/{id}</c> (T22): the owner changes the name and/or the notices of a saved place; the id, point and cell stay.</summary>
public sealed class LugarPatchTests
{
    private static readonly (double Lat, double Lon) Casa = (-17.7801, -63.179);

    private static Task<HttpResponseMessage> Patch(NotificacionesHost host, string bearer, Guid id, object body) =>
        host.Host.Send(HttpMethod.Patch, $"/api/lugares/{id}", bearer, body);

    [Fact]
    public async Task The_owner_renames_a_place_and_turns_its_notices_off_keeping_the_id_and_point()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, idAna) = await host.Incidentes.Ciudadano();
        var id = await host.GuardarLugarOk(ana, "Casa", Casa);
        var antes = Assert.Single(host.Datos.LugaresDe(idAna));

        var nombre = await Patch(host, ana, id, new { nombre = "  Casa de mamá  " });
        var avisos = await Patch(host, ana, id, new { recibirAvisos = false });
        var ambos = await Patch(host, ana, id, new { nombre = "Mamá", recibirAvisos = true });

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK), (nombre.StatusCode, avisos.StatusCode, ambos.StatusCode));
        Assert.Equal(("Casa de mamá", true), Leer(await NotificacionesHost.Data(nombre)));
        Assert.Equal(("Casa de mamá", false), Leer(await NotificacionesHost.Data(avisos)));
        var data = await NotificacionesHost.Data(ambos);
        Assert.Equal(("Mamá", true), Leer(data));
        Assert.Equal((id, Casa.Lat, Casa.Lon), (data.GetProperty("id").GetGuid(), data.GetProperty("lat").GetDouble(), data.GetProperty("lon").GetDouble()));
        Assert.Equal(antes with { Nombre = "Mamá", RecibirAvisos = true }, Assert.Single(host.Datos.LugaresDe(idAna)));
    }

    private static (string?, bool) Leer(System.Text.Json.JsonElement data) => (data.GetProperty("nombre").GetString(), data.GetProperty("recibirAvisos").GetBoolean());

    [Fact]
    public async Task Turning_notices_off_stops_zone_notices_for_that_place()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, idAna) = await host.Incidentes.Ciudadano();
        var id = await host.GuardarLugarOk(ana, "Casa", Casa);
        Assert.Equal(HttpStatusCode.OK, (await Patch(host, ana, id, new { recibirAvisos = false })).StatusCode);
        var celda = unchecked((long)GridH3.Celda(Casa.Lat, Casa.Lon));

        var cuentas = await host.Datos.ListarCuentasConAvisosEnCeldasAsync([celda], CancellationToken.None);

        Assert.DoesNotContain(idAna, cuentas);
    }

    [Fact]
    public async Task Another_accounts_place_or_an_unknown_id_is_404_and_nothing_changes()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, idAna) = await host.Incidentes.Ciudadano();
        var (beto, _) = await host.Incidentes.Ciudadano();
        var id = await host.GuardarLugarOk(ana, "Casa", Casa);
        var antes = Assert.Single(host.Datos.LugaresDe(idAna));

        var ajeno = await Patch(host, beto, id, new { nombre = "Mío" });
        var inexistente = await Patch(host, ana, Guid.NewGuid(), new { nombre = "Otro" });

        Assert.Equal((HttpStatusCode.NotFound, "El lugar no existe."), (ajeno.StatusCode, await AlertaHost.Detail(ajeno)));
        Assert.Equal((HttpStatusCode.NotFound, "El lugar no existe."), (inexistente.StatusCode, await AlertaHost.Detail(inexistente)));
        Assert.Equal(antes, Assert.Single(host.Datos.LugaresDe(idAna)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Patch, $"/api/lugares/{id}", null, new { nombre = "x" })).StatusCode);
    }

    [Theory]
    [InlineData("""{"nombre":"   "}""", "Poné un nombre para el lugar (hasta 100 caracteres).")]
    [InlineData("""{"nombre":null,"recibirAvisos":null}""", "Indicá el nombre o recibirAvisos para cambiar.")]
    [InlineData("""{}""", "Indicá el nombre o recibirAvisos para cambiar.")]
    [InlineData("""{"lat":-17.79,"lon":-63.17}""", "La ubicación de un lugar no se cambia: borralo y guardá uno nuevo.")]
    [InlineData("""{"nombre":"Casa","lat":-17.79}""", "La ubicación de un lugar no se cambia: borralo y guardá uno nuevo.")]
    public async Task Invalid_changes_are_400_and_nothing_changes(string json, string detalle)
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, idAna) = await host.Incidentes.Ciudadano();
        var id = await host.GuardarLugarOk(ana, "Casa", Casa);
        var antes = Assert.Single(host.Datos.LugaresDe(idAna));

        var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/lugares/{id}") { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new("Bearer", ana);
        var response = await host.Host.Client.SendAsync(request);

        Assert.Equal((HttpStatusCode.BadRequest, detalle), (response.StatusCode, await AlertaHost.Detail(response)));
        Assert.Equal(antes, Assert.Single(host.Datos.LugaresDe(idAna)));
    }

    [Fact]
    public async Task A_name_longer_than_100_characters_is_rejected_like_on_creation()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, _) = await host.Incidentes.Ciudadano();
        var id = await host.GuardarLugarOk(ana, "Casa", Casa);

        var larga = await Patch(host, ana, id, new { nombre = new string('a', 101) });
        var justa = await Patch(host, ana, id, new { nombre = new string('a', 100) });

        Assert.Equal((HttpStatusCode.BadRequest, "Poné un nombre para el lugar (hasta 100 caracteres)."), (larga.StatusCode, await AlertaHost.Detail(larga)));
        Assert.Equal(HttpStatusCode.OK, justa.StatusCode);
    }

    [Fact]
    public async Task Post_and_delete_still_work_as_before()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, idAna) = await host.Incidentes.Ciudadano();
        var id = await host.GuardarLugarOk(ana, "Casa", Casa);

        Assert.Equal(HttpStatusCode.NoContent, (await host.Host.Send(HttpMethod.Delete, $"/api/lugares/{id}", ana)).StatusCode);
        Assert.Empty(host.Datos.LugaresDe(idAna));
        Assert.Equal(HttpStatusCode.NotFound, (await Patch(host, ana, id, new { nombre = "x" })).StatusCode);
    }
}
