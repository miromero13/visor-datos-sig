using System.Net;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>Saved places and push devices (plan §8, Etapa 8): <c>/api/lugares</c> and <c>/api/push/dispositivos</c>.</summary>
public sealed class LugarDispositivoEndpointTests
{
    private static readonly (double Lat, double Lon) Casa = (-17.7801, -63.179);
    private static readonly (double Lat, double Lon) Trabajo = (-17.7901, -63.169);

    // ---- Lugares ----

    [Fact]
    public async Task A_saved_place_stores_a_point_and_its_res_9_cell_and_only_its_account_sees_it()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, idAna) = await host.Incidentes.Ciudadano();
        var (beto, _) = await host.Incidentes.Ciudadano();

        var response = await host.GuardarLugar(ana, "  Casa  ", Casa.Lat, Casa.Lon);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var data = await NotificacionesHost.Data(response);
        Assert.Equal(("Casa", Casa.Lat, Casa.Lon, true), (data.GetProperty("nombre").GetString(), data.GetProperty("lat").GetDouble(), data.GetProperty("lon").GetDouble(), data.GetProperty("recibirAvisos").GetBoolean()));
        var lugar = Assert.Single(host.Datos.LugaresDe(idAna));
        Assert.Equal((data.GetProperty("id").GetGuid(), "Casa", Casa.Lat, Casa.Lon, unchecked((long)GridH3.Celda(Casa.Lat, Casa.Lon)), true, host.Incidentes.Reloj.Now),
            (lugar.IdLugar, lugar.Nombre, lugar.Lat, lugar.Lon, lugar.CeldaH3, lugar.RecibirAvisos, lugar.FechaAlta));
        Assert.Contains(host.H3.Calls, c => c == (Casa.Lat, Casa.Lon, (byte)9));
        Assert.False(data.TryGetProperty("celdaH3", out _));

        var propios = await NotificacionesHost.Data(await host.Host.Send(HttpMethod.Get, "/api/lugares", ana));
        Assert.Equal(lugar.IdLugar, Assert.Single(propios.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Equal(10, propios.GetProperty("maximo").GetInt32());
        Assert.Empty((await NotificacionesHost.Data(await host.Host.Send(HttpMethod.Get, "/api/lugares", beto))).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task A_place_can_be_saved_without_notices()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, idAna) = await host.Incidentes.Ciudadano();

        var response = await host.GuardarLugar(ana, "Trabajo", Trabajo.Lat, Trabajo.Lon, recibirAvisos: false);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False((await NotificacionesHost.Data(response)).GetProperty("recibirAvisos").GetBoolean());
        Assert.False(Assert.Single(host.Datos.LugaresDe(idAna)).RecibirAvisos);
    }

    [Theory]
    [InlineData(null, -17.78, -63.18, "Poné un nombre para el lugar (hasta 100 caracteres).")]
    [InlineData("   ", -17.78, -63.18, "Poné un nombre para el lugar (hasta 100 caracteres).")]
    [InlineData("Casa", null, -63.18, "Indicá la ubicación del lugar con lat y lon.")]
    [InlineData("Casa", -17.78, null, "Indicá la ubicación del lugar con lat y lon.")]
    [InlineData("Casa", 91.0, -63.18, "Indicá la ubicación del lugar con lat y lon.")]
    [InlineData("Casa", -17.78, -181.0, "Indicá la ubicación del lugar con lat y lon.")]
    public async Task An_invalid_place_is_rejected_and_nothing_is_stored(string? nombre, double? lat, double? lon, string detalle)
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, idAna) = await host.Incidentes.Ciudadano();

        var response = await host.GuardarLugar(ana, nombre, lat, lon);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(detalle, await AlertaHost.Detail(response));
        Assert.Empty(host.Datos.LugaresDe(idAna));
    }

    [Fact]
    public async Task A_name_longer_than_100_characters_is_rejected()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, idAna) = await host.Incidentes.Ciudadano();

        var response = await host.GuardarLugar(ana, new string('a', 101), Casa.Lat, Casa.Lon);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Poné un nombre para el lugar (hasta 100 caracteres).", await AlertaHost.Detail(response));
        Assert.Empty(host.Datos.LugaresDe(idAna));
        Assert.Equal(HttpStatusCode.Created, (await host.GuardarLugar(ana, new string('a', 100), Casa.Lat, Casa.Lon)).StatusCode);
    }

    [Fact]
    public async Task The_number_of_places_per_account_is_limited_by_configuration()
    {
        await using var host = await NotificacionesHost.StartAsync(new Dictionary<string, string?> { ["Lugares:MaxPorCuenta"] = "2" });
        var (ana, idAna) = await host.Incidentes.Ciudadano();
        var (beto, idBeto) = await host.Incidentes.Ciudadano();
        await host.GuardarLugarOk(ana, "Casa", Casa);
        await host.GuardarLugarOk(ana, "Trabajo", Trabajo);

        var response = await host.GuardarLugar(ana, "Facultad", Casa.Lat, Casa.Lon);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Ya guardaste 2 lugares, el máximo. Borrá uno para guardar otro.", await AlertaHost.Detail(response));
        Assert.Equal(["Casa", "Trabajo"], host.Datos.LugaresDe(idAna).Select(l => l.Nombre));
        Assert.Equal(2, (await NotificacionesHost.Data(await host.Host.Send(HttpMethod.Get, "/api/lugares", ana))).GetProperty("maximo").GetInt32());
        // The limit is per account.
        await host.GuardarLugarOk(beto, "Casa", Casa);
        Assert.Single(host.Datos.LugaresDe(idBeto));
    }

    [Fact]
    public async Task Deleting_a_place_only_works_on_the_own_places()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, idAna) = await host.Incidentes.Ciudadano();
        var (beto, _) = await host.Incidentes.Ciudadano();
        var casa = await host.GuardarLugarOk(ana, "Casa", Casa);

        var ajeno = await host.Host.Send(HttpMethod.Delete, $"/api/lugares/{casa}", beto);
        Assert.Equal(HttpStatusCode.NotFound, ajeno.StatusCode);
        Assert.Equal("El lugar no existe.", await AlertaHost.Detail(ajeno));
        Assert.Single(host.Datos.LugaresDe(idAna));

        Assert.Equal(HttpStatusCode.NoContent, (await host.Host.Send(HttpMethod.Delete, $"/api/lugares/{casa}", ana)).StatusCode);
        Assert.Empty(host.Datos.LugaresDe(idAna));
        Assert.Equal(HttpStatusCode.NotFound, (await host.Host.Send(HttpMethod.Delete, $"/api/lugares/{casa}", ana)).StatusCode);
    }

    [Fact]
    public async Task Places_and_devices_need_an_Alerta_session()
    {
        await using var host = await NotificacionesHost.StartAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Get, "/api/lugares")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Post, "/api/lugares", json: new { nombre = "Casa", lat = Casa.Lat, lon = Casa.Lon })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Delete, $"/api/lugares/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Post, "/api/push/dispositivos", json: new { token = "t" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Delete, $"/api/push/dispositivos/{Guid.NewGuid()}")).StatusCode);
        Assert.Empty(host.Datos.Lugares);
        Assert.Empty(host.Datos.Dispositivos);
    }

    // ---- Dispositivos ----

    [Fact]
    public async Task Registering_a_device_stores_its_token_and_registering_it_again_moves_it_to_the_current_account()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, idAna) = await host.Incidentes.Ciudadano();
        var (beto, idBeto) = await host.Incidentes.Ciudadano();

        var creado = await host.RegistrarDispositivo(ana, "token-del-celular", "android");

        Assert.Equal(HttpStatusCode.Created, creado.StatusCode);
        var data = await NotificacionesHost.Data(creado);
        Assert.Equal(("Android", true, false), (data.GetProperty("plataforma").GetString(), data.GetProperty("activo").GetBoolean(), data.GetProperty("avisosPendientes").GetBoolean()));
        Assert.False(data.TryGetProperty("token", out _));
        var dispositivo = Assert.Single(host.Datos.Dispositivos);
        Assert.Equal((data.GetProperty("id").GetGuid(), idAna, "token-del-celular", "Android", true), (dispositivo.IdDispositivo, dispositivo.IdCuenta, dispositivo.TokenFcm, dispositivo.Plataforma, dispositivo.Activo));

        // Same phone, another person signs in: the token now belongs to that account only.
        await host.Datos.DesactivarAsync([dispositivo.IdDispositivo], CancellationToken.None);
        var movido = await host.RegistrarDispositivo(beto, "token-del-celular", "Android");

        Assert.Equal(HttpStatusCode.OK, movido.StatusCode);
        Assert.Equal(dispositivo.IdDispositivo, (await NotificacionesHost.Data(movido)).GetProperty("id").GetGuid());
        var ahora = Assert.Single(host.Datos.Dispositivos);
        Assert.Equal((idBeto, true), (ahora.IdCuenta, ahora.Activo));
        Assert.Empty(await host.Datos.ListarActivosDeCuentasAsync([idAna], CancellationToken.None));
    }

    [Theory]
    [InlineData(null, "Android", "Falta el token de notificaciones del dispositivo.")]
    [InlineData("  ", "Android", "Falta el token de notificaciones del dispositivo.")]
    [InlineData("token", "iOS", "Plataforma no válida. Usá Android o Web.")]
    public async Task An_invalid_device_is_rejected_and_nothing_is_stored(string? token, string? plataforma, string detalle)
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, _) = await host.Incidentes.Ciudadano();

        var response = await host.RegistrarDispositivo(ana, token, plataforma);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(detalle, await AlertaHost.Detail(response));
        Assert.Empty(host.Datos.Dispositivos);
    }

    [Fact]
    public async Task A_token_longer_than_the_column_is_rejected()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, _) = await host.Incidentes.Ciudadano();

        var response = await host.RegistrarDispositivo(ana, new string('t', 513));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("El token de notificaciones no es válido.", await AlertaHost.Detail(response));
        Assert.Empty(host.Datos.Dispositivos);
    }

    [Fact]
    public async Task The_platform_defaults_to_Android_and_the_validator_opt_in_is_stored_on_the_device()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);

        var response = await host.RegistrarDispositivo(validador, "token-validador", plataforma: null, avisosPendientes: true);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var dispositivo = Assert.Single(host.Datos.Dispositivos);
        Assert.Equal(("Android", true), (dispositivo.Plataforma, dispositivo.AvisosPendientes));
        Assert.True((await NotificacionesHost.Data(response)).GetProperty("avisosPendientes").GetBoolean());
    }

    [Fact]
    public async Task Unregistering_a_device_only_works_on_the_own_devices()
    {
        await using var host = await NotificacionesHost.StartAsync();
        var (ana, _) = await host.Incidentes.Ciudadano();
        var (beto, _) = await host.Incidentes.Ciudadano();
        var id = await host.RegistrarDispositivoOk(ana, "token-ana");

        var ajeno = await host.Host.Send(HttpMethod.Delete, $"/api/push/dispositivos/{id}", beto);
        Assert.Equal(HttpStatusCode.NotFound, ajeno.StatusCode);
        Assert.Equal("El dispositivo no existe.", await AlertaHost.Detail(ajeno));
        Assert.Single(host.Datos.Dispositivos);

        // Sign-out (Etapa 8): the app unregisters the device and it stops receiving notices.
        Assert.Equal(HttpStatusCode.NoContent, (await host.Host.Send(HttpMethod.Delete, $"/api/push/dispositivos/{id}", ana)).StatusCode);
        Assert.Empty(host.Datos.Dispositivos);
    }
}
