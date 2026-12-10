using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AlertaCore;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// POST /api/rutas, GET /api/grafo/vigente(/archivo) and GET /api/restricciones/vigentes over the synthetic graphs of
/// engine/fixtures/equivalence through the real native library (P/Invoke).
/// </summary>
public sealed class RuteoEndpointTests
{
    // dos_caminos: 50 (-17.78, -63.18) —60— 51 (-17.78, -63.178); 50 —61— 52 (-17.781, -63.179) —62— 51.
    private static readonly (double Lat, double Lon) Origen = (-17.7801, -63.1799);   // on 61, 10 % from node 50
    private static readonly (double Lat, double Lon) Destino = (-17.7801, -63.1781);  // on 62, 10 % from node 51
    private static readonly (double Lat, double Lon) Nodo50 = (-17.78, -63.18);
    private static readonly (double Lat, double Lon) Nodo51 = (-17.78, -63.178);
    private static readonly (double, double)[] OsrmPor60 = [Origen, Nodo50, Nodo51, Destino];
    private const string FechaOsm = "2025-12-08T00:00:00+00:00";

    private static object Cuerpo((double Lat, double Lon) o, (double Lat, double Lon) d, object? osrm = null, string canal = "App", int? osrmPrecision = null) =>
        osrmPrecision is null
            ? new { origen = RuteoHost.Punto(o.Lat, o.Lon), destino = RuteoHost.Punto(d.Lat, d.Lon), osrm, canal }
            : new { origen = RuteoHost.Punto(o.Lat, o.Lon), destino = RuteoHost.Punto(d.Lat, d.Lon), osrm, osrmPrecision, canal };

    private static DateTimeOffset Ahora => DateTimeOffset.UtcNow;

    // ---- Elección de motor (§5.2) ----

    [Fact]
    public async Task An_osrm_route_crossing_an_active_block_is_replaced_by_the_graph_route_V18()
    {
        await using var host = await RuteoHost.StartAsync(seed: r => r.Add(10, 60, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1)));
        var response = await host.Ruta(await host.Ciudadano(), Cuerpo(Origen, Destino, RuteoHost.Linea(OsrmPor60)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await RuteoHost.Data(response);
        Assert.Equal("grafo", data.GetProperty("motor").GetString());
        Assert.Equal("Ruta", data.GetProperty("resultado").GetString());
        Assert.Equal(DateTimeOffset.Parse(FechaOsm), data.GetProperty("fechaInstantaneaOsm").GetDateTimeOffset());
        Assert.Equal([61L, 62L], RuteoHost.Tramos(data));
        var ruta = data.GetProperty("ruta");
        var geometria = ruta.GetProperty("geometria");
        Assert.Equal("LineString", geometria.GetProperty("type").GetString());
        var coords = geometria.GetProperty("coordinates").EnumerateArray().Select(c => (Lon: c[0].GetDouble(), Lat: c[1].GetDouble())).ToArray();
        // Starts and ends at the snapped points (on the segments, within a few millimetres of the requested ones).
        Assert.InRange(Math.Abs(coords[0].Lon - -63.1799) + Math.Abs(coords[0].Lat - -17.7801), 0, 1e-6);
        Assert.Contains((-63.179, -17.781), coords);  // passes through node 52, never along 60
        Assert.InRange(Math.Abs(coords[^1].Lon - -63.1781) + Math.Abs(coords[^1].Lat - -17.7801), 0, 1e-6);
        Assert.InRange(ruta.GetProperty("distanciaM").GetDouble(), 270, 282);
        Assert.True(ruta.GetProperty("duracionS").GetDouble() > 0);
        var tramo = ruta.GetProperty("tramos")[0];
        Assert.Equal(50, tramo.GetProperty("desdeNodo").GetInt64());
        Assert.Equal(52, tramo.GetProperty("hastaNodo").GetInt64());
    }

    [Fact]
    public async Task An_encoded_polyline_from_osrm_is_checked_the_same_way()
    {
        await using var host = await RuteoHost.StartAsync(seed: r => r.Add(10, 60, RestrictionKind.Bloqueo, Ahora.AddHours(-1), null));
        var token = await host.Ciudadano();
        var por5 = await RuteoHost.Data(await host.Ruta(token, Cuerpo(Origen, Destino, RuteoHost.Polilinea(5, OsrmPor60))));
        var por6 = await RuteoHost.Data(await host.Ruta(token, Cuerpo(Origen, Destino, RuteoHost.Polilinea(6, OsrmPor60), osrmPrecision: 6)));
        Assert.Equal("grafo", por5.GetProperty("motor").GetString());
        Assert.Equal("grafo", por6.GetProperty("motor").GetString());
        Assert.Equal([61L, 62L], RuteoHost.Tramos(por6));
    }

    [Fact]
    public async Task An_osrm_route_without_active_restrictions_is_confirmed_as_osrm()
    {
        await using var host = await RuteoHost.StartAsync();
        var response = await host.Ruta(await host.Ciudadano(), Cuerpo(Origen, Destino, RuteoHost.Linea(OsrmPor60), canal: "Web"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await RuteoHost.Data(response);
        Assert.Equal("osrm", data.GetProperty("motor").GetString());
        Assert.Equal("Ruta", data.GetProperty("resultado").GetString());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("ruta").ValueKind);
        Assert.Equal(DateTimeOffset.Parse(FechaOsm), data.GetProperty("fechaInstantaneaOsm").GetDateTimeOffset());
    }

    [Fact]
    public async Task A_restriction_elsewhere_does_not_divert_an_osrm_route()
    {
        // 61 is blocked; the OSRM route goes along 60 and only shares node 50 with 61 (45° apart).
        await using var host = await RuteoHost.StartAsync(seed: r => r.Add(10, 61, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1)));
        var linea = RuteoHost.Linea(Nodo50, Nodo51);
        var data = await RuteoHost.Data(await host.Ruta(await host.Ciudadano(), Cuerpo(Nodo50, Nodo51, linea)));
        Assert.Equal("osrm", data.GetProperty("motor").GetString());
    }

    [Fact]
    public async Task An_expired_restriction_is_ignored()
    {
        await using var host = await RuteoHost.StartAsync(seed: r => r.Add(10, 60, RestrictionKind.Bloqueo, Ahora.AddHours(-2), Ahora.AddHours(-1)));
        var token = await host.Ciudadano();

        var conOsrm = await RuteoHost.Data(await host.Ruta(token, Cuerpo(Origen, Destino, RuteoHost.Linea(OsrmPor60))));
        Assert.Equal("osrm", conOsrm.GetProperty("motor").GetString());

        var sinOsrm = await RuteoHost.Data(await host.Ruta(token, Cuerpo(Origen, Destino)));
        Assert.Equal("grafo", sinOsrm.GetProperty("motor").GetString());
        Assert.Equal([61L, 60L, 62L], RuteoHost.Tramos(sinOsrm));
    }

    [Fact]
    public async Task An_inactive_or_future_restriction_does_not_divert_the_route()
    {
        await using var host = await RuteoHost.StartAsync(seed: r =>
        {
            r.Add(10, 60, RestrictionKind.Bloqueo, Ahora.AddHours(-1), null, activa: false);
            r.Add(10, 60, RestrictionKind.Bloqueo, Ahora.AddHours(1), Ahora.AddHours(2));
            r.Add(99, 60, RestrictionKind.Bloqueo, Ahora.AddHours(-1), null); // another snapshot
        });
        var data = await RuteoHost.Data(await host.Ruta(await host.Ciudadano(), Cuerpo(Origen, Destino, RuteoHost.Linea(OsrmPor60))));
        Assert.Equal("osrm", data.GetProperty("motor").GetString());
    }

    [Fact]
    public async Task Without_osrm_geometry_the_graph_computes_the_route()
    {
        await using var host = await RuteoHost.StartAsync();
        var data = await RuteoHost.Data(await host.Ruta(await host.Ciudadano(), Cuerpo(Origen, Destino)));
        Assert.Equal("grafo", data.GetProperty("motor").GetString());
        Assert.Equal("Ruta", data.GetProperty("resultado").GetString());
        Assert.Equal([61L, 60L, 62L], RuteoHost.Tramos(data));
        Assert.Equal(DateTimeOffset.Parse(FechaOsm), data.GetProperty("fechaInstantaneaOsm").GetDateTimeOffset());
    }

    [Fact]
    public async Task A_penalty_never_gives_SinRuta()
    {
        await using var host = await RuteoHost.StartAsync(seed: r =>
        {
            foreach (var tramo in new long[] { 60, 61, 62 }) r.Add(10, tramo, RestrictionKind.Penalizacion, Ahora.AddHours(-1), null, factor: 50_000);
        });
        var token = await host.Ciudadano();
        var conOsrm = await RuteoHost.Data(await host.Ruta(token, Cuerpo(Origen, Destino, RuteoHost.Linea(OsrmPor60))));
        Assert.Equal("grafo", conOsrm.GetProperty("motor").GetString());
        Assert.Equal("Ruta", conOsrm.GetProperty("resultado").GetString());
        Assert.NotEmpty(RuteoHost.Tramos(conOsrm));
    }

    [Fact]
    public async Task A_penalty_diverts_the_graph_route_to_the_cheaper_alternative()
    {
        await using var host = await RuteoHost.StartAsync(seed: r => r.Add(10, 60, RestrictionKind.Penalizacion, Ahora.AddHours(-1), null, factor: 3000));
        var data = await RuteoHost.Data(await host.Ruta(await host.Ciudadano(), Cuerpo(Origen, Destino, RuteoHost.Linea(OsrmPor60))));
        Assert.Equal("grafo", data.GetProperty("motor").GetString());
        Assert.Equal([61L, 62L], RuteoHost.Tramos(data));
    }

    [Fact]
    public async Task A_block_with_no_alternative_gives_SinRuta_without_a_line_V3()
    {
        // geometria: 4 —9 (one way 4→1)— 1 —7— 2 —8— 3. Blocking 7 leaves no way from 9 to 8.
        await using var host = await RuteoHost.StartAsync("geometria", seed: r => r.Add(10, 7, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1)));
        var token = await host.Ciudadano();
        var o = (-17.7818, -63.18006);
        var d = (-17.7818, -63.17584);
        var osrm = RuteoHost.Linea(o, (-17.78, -63.18), (-17.78, -63.176), d);

        var response = await host.Ruta(token, Cuerpo(o, d, osrm));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await RuteoHost.Data(response);
        Assert.Equal("grafo", data.GetProperty("motor").GetString());
        Assert.Equal("SinRuta", data.GetProperty("resultado").GetString());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("ruta").ValueKind);
        Assert.Equal(DateTimeOffset.Parse(FechaOsm), data.GetProperty("fechaInstantaneaOsm").GetDateTimeOffset());

        var sinOsrm = await RuteoHost.Data(await host.Ruta(token, Cuerpo(o, d)));
        Assert.Equal("SinRuta", sinOsrm.GetProperty("resultado").GetString());
    }

    [Fact]
    public async Task A_one_way_street_is_not_traveled_backwards_V11()
    {
        // topologia: 30 —40 (one way 30→31)— 31, isolated.
        await using var host = await RuteoHost.StartAsync("topologia");
        var token = await host.Ciudadano();
        var a = (-17.786, -63.17975);
        var b = (-17.786, -63.17925);

        var aFavor = await RuteoHost.Data(await host.Ruta(token, Cuerpo(a, b)));
        Assert.Equal("Ruta", aFavor.GetProperty("resultado").GetString());
        Assert.Equal([40L], RuteoHost.Tramos(aFavor));

        var enContra = await RuteoHost.Data(await host.Ruta(token, Cuerpo(b, a)));
        Assert.Equal("SinRuta", enContra.GetProperty("resultado").GetString());
        Assert.Equal(JsonValueKind.Null, enContra.GetProperty("ruta").ValueKind);
    }

    [Fact]
    public async Task A_point_off_the_network_answers_FueraDeRed_with_the_nearest_distance()
    {
        await using var host = await RuteoHost.StartAsync();
        var data = await RuteoHost.Data(await host.Ruta(await host.Ciudadano(), Cuerpo((-17.7900, -63.1799), Destino)));
        Assert.Equal("grafo", data.GetProperty("motor").GetString());
        Assert.Equal("FueraDeRed", data.GetProperty("resultado").GetString());
        Assert.Equal("origen", data.GetProperty("punto").GetString());
        Assert.InRange(data.GetProperty("nearest_cm").GetInt64(), 25_001, 120_000);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("ruta").ValueKind);
        Assert.Equal(DateTimeOffset.Parse(FechaOsm), data.GetProperty("fechaInstantaneaOsm").GetDateTimeOffset());
        var registrada = Assert.Single(host.Rutas.Filas);
        Assert.Equal(("grafo", "FueraDeRed"), (registrada.Motor, registrada.Resultado));

        var destino = await RuteoHost.Data(await host.Ruta(await host.Ciudadano(), Cuerpo(Origen, (-17.7900, -63.1781))));
        Assert.Equal("destino", destino.GetProperty("punto").GetString());
    }

    // ---- Acceso (D40, V33) ----

    [Fact]
    public async Task Routes_need_a_session_and_a_citizen_session_works_V33()
    {
        await using var host = await RuteoHost.StartAsync();
        var anonimo = await host.Ruta(null, Cuerpo(Origen, Destino));
        Assert.Equal(HttpStatusCode.Unauthorized, anonimo.StatusCode);
        Assert.Empty(host.Rutas.Filas);

        var ciudadano = await host.Ruta(await host.Ciudadano(), Cuerpo(Origen, Destino, canal: "Web"));
        Assert.Equal(HttpStatusCode.OK, ciudadano.StatusCode);
        Assert.Single(host.Rutas.Filas);
    }

    [Fact]
    public async Task A_water_module_session_cannot_ask_for_a_route()
    {
        await using var host = await RuteoHost.StartAsync();
        host.Host.Local.Add(7, "operador", "clave-local", "Cortador");
        var login = await host.Host.Client.PostAsJsonAsync("/api/auth/login", new { login = "operador", password = "clave-local", rememberMe = false });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var agua = (await RuteoHost.Data(login)).GetProperty("accessToken").GetString();
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Ruta(agua, Cuerpo(Origen, Destino))).StatusCode);
        Assert.Empty(host.Rutas.Filas);
    }

    [Fact]
    public async Task Routes_are_rate_limited_per_account()
    {
        await using var host = await RuteoHost.StartAsync(settings: new Dictionary<string, string?> { ["RateLimits:PorCuenta:PermitLimit"] = "2" });
        var token = await host.Ciudadano();
        Assert.Equal(HttpStatusCode.OK, (await host.Ruta(token, Cuerpo(Origen, Destino))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Ruta(token, Cuerpo(Origen, Destino))).StatusCode);
        var tercera = await host.Ruta(token, Cuerpo(Origen, Destino));
        Assert.Equal(HttpStatusCode.TooManyRequests, tercera.StatusCode);
        Assert.Equal(2, host.Rutas.Filas.Count);
        var otra = await host.ConRoles(RolesAlerta.Ciudadano);
        Assert.Equal(HttpStatusCode.OK, (await host.Ruta(otra, Cuerpo(Origen, Destino))).StatusCode);
    }

    [Theory]
    [InlineData("""{"origen":{"lat":-17.7801,"lon":-63.1799},"destino":{"lat":-17.7801,"lon":-63.1781}}""", "Indicá el canal: App o Web.")]
    [InlineData("""{"origen":{"lat":-17.7801,"lon":-63.1799},"destino":{"lat":-17.7801,"lon":-63.1781},"canal":"Tele"}""", "Indicá el canal: App o Web.")]
    [InlineData("""{"destino":{"lat":-17.7801,"lon":-63.1781},"canal":"App"}""", "Indicá el origen y el destino con lat y lon.")]
    [InlineData("""{"origen":{"lat":-97,"lon":-63.1799},"destino":{"lat":-17.7801,"lon":-63.1781},"canal":"App"}""", "Indicá el origen y el destino con lat y lon.")]
    [InlineData("""{"origen":{"lat":-17.7801,"lon":-63.1799},"destino":{"lat":-17.7801,"lon":-63.1781},"canal":"App","osrm":{"type":"Point","coordinates":[-63.18,-17.78]}}""", "La geometría de OSRM no es válida: mandá una polilínea codificada o un LineString GeoJSON.")]
    [InlineData("""{"origen":{"lat":-17.7801,"lon":-63.1799},"destino":{"lat":-17.7801,"lon":-63.1781},"canal":"App","osrm":"~~~"}""", "La geometría de OSRM no es válida: mandá una polilínea codificada o un LineString GeoJSON.")]
    [InlineData("""{"origen":{"lat":-17.7801,"lon":-63.1799},"destino":{"lat":-17.7801,"lon":-63.1781},"canal":"App","osrm":"_p~iF~ps|U","osrmPrecision":7}""", "osrmPrecision debe ser 5 o 6.")]
    public async Task Invalid_requests_answer_400_in_spanish_and_record_nothing(string json, string detail)
    {
        await using var host = await RuteoHost.StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/rutas") { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await host.Ciudadano());
        var response = await host.Host.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(detail, await AlertaHost.Detail(response));
        Assert.Empty(host.Rutas.Filas);
    }

    // ---- RutasSolicitadas (D37) ----

    [Fact]
    public async Task Each_route_records_canal_motor_resultado_and_only_the_h3_cell_of_the_origin()
    {
        await using var host = await RuteoHost.StartAsync(seed: r => r.Add(10, 60, RestrictionKind.Bloqueo, Ahora.AddHours(-1), null));
        var token = await host.Ciudadano();
        await host.Ruta(token, Cuerpo(Origen, Destino, RuteoHost.Linea(OsrmPor60), canal: "Web"));
        await host.Ruta(token, Cuerpo(Nodo50, Nodo51, RuteoHost.Linea((-17.781, -63.179), (-17.781, -63.1791)), canal: "App"));

        var filas = host.Rutas.Filas.ToArray();
        Assert.Equal(2, filas.Length);
        Assert.Equal(("Web", "grafo", "Ruta", (long?)unchecked((long)FakeH3.Celda)), (filas[0].Canal, filas[0].Motor, filas[0].Resultado, filas[0].CeldaH3Origen));
        Assert.Equal(("App", "osrm", "Ruta"), (filas[1].Canal, filas[1].Motor, filas[1].Resultado));
        Assert.All(filas, f => Assert.InRange(f.Fecha, Ahora.AddMinutes(-1), Ahora.AddMinutes(1)));
        // Only the origin is indexed, at resolution 7; the destination never reaches the indexer.
        Assert.Equal([(Origen.Lat, Origen.Lon, (byte)7), (Nodo50.Lat, Nodo50.Lon, (byte)7)], host.H3.Calls.ToArray());
        // The stored row has no account and no coordinates.
        Assert.Equal(["Fecha", "Canal", "Motor", "Resultado", "CeldaH3Origen"], typeof(RutaSolicitada).GetProperties().Select(p => p.Name).ToArray());
    }

    [Fact]
    public void The_native_indexer_returns_the_same_H3_cell_as_alerta_core()
    {
        // Plaza 24 de Septiembre; reference values shared with engine/alerta-ffi and AlertaCore.Tests.
        var h3 = new NativeH3Indexer();
        Assert.Equal(0x878b221a4ffffffUL, h3.Cell(-17.7834, -63.1821, 7));
        Assert.Equal(0x898b221a42fffffUL, h3.Cell(-17.7834, -63.1821, 9));
    }

    [Fact]
    public void The_native_indexer_returns_no_cell_for_invalid_input()
    {
        var h3 = new NativeH3Indexer();
        Assert.Null(h3.Cell(-117.0, -63.18, 7));
        Assert.Null(h3.Cell(double.NaN, -63.18, 7));
        Assert.Null(h3.Cell(-17.78, -63.18, 16));
    }

    [Fact]
    public void The_API_registers_the_native_indexer_by_default()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        services.AddAlertaRuteo(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        Assert.Equal(typeof(NativeH3Indexer), services.Single(d => d.ServiceType == typeof(IH3Indexer)).ImplementationType);
    }

    // ---- Sin grafo ----

    [Fact]
    public async Task Without_a_loaded_graph_every_routing_endpoint_answers_503()
    {
        await using var host = await RuteoHost.StartAsync(grafo: null);
        var ciudadano = await host.Ciudadano();
        var validador = await host.ConRoles(RolesAlerta.Ciudadano, RolesAlerta.Validador);

        var ruta = await host.Ruta(ciudadano, Cuerpo(Origen, Destino, RuteoHost.Linea(OsrmPor60)));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ruta.StatusCode);
        Assert.Equal("El ruteo no está disponible: todavía no hay un grafo vial cargado. Volvé a intentar en unos minutos.", await AlertaHost.Detail(ruta));
        Assert.Empty(host.Rutas.Filas);
        foreach (var path in new[] { "/api/grafo/vigente", "/api/grafo/vigente/archivo", "/api/restricciones/vigentes" })
        {
            var response = await host.Host.Send(HttpMethod.Get, path, validador);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("El ruteo no está disponible: todavía no hay un grafo vial cargado. Volvé a intentar en unos minutos.", await AlertaHost.Detail(response));
        }
    }

    // ---- Grafo vigente (PT-63) ----

    [Theory]
    [InlineData("/api/grafo/vigente")]
    [InlineData("/api/grafo/vigente/archivo")]
    [InlineData("/api/restricciones/vigentes")]
    public async Task Graph_and_restriction_endpoints_are_for_validators_and_crews(string path)
    {
        await using var host = await RuteoHost.StartAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Get, path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Get, path, await host.Ciudadano())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, path, await host.ConRoles(RolesAlerta.Ciudadano, RolesAlerta.Validador))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, path, await host.ConRoles(RolesAlerta.Cuadrilla))).StatusCode);
    }

    [Fact]
    public async Task The_current_graph_metadata_comes_from_the_registry_and_the_file()
    {
        await using var host = await RuteoHost.StartAsync();
        var data = await RuteoHost.Data(await host.Host.Send(HttpMethod.Get, "/api/grafo/vigente", await host.ConRoles(RolesAlerta.Validador)));
        var archivo = Fixtures.Archivo("dos_caminos");
        Assert.Equal(1, data.GetProperty("idArchivoGrafo").GetInt32());
        Assert.Equal(1, data.GetProperty("versionFormato").GetInt32());
        Assert.Equal("0.1.0", data.GetProperty("versionMotor").GetString());
        Assert.Equal(archivo.Suma, data.GetProperty("sha256").GetString());
        Assert.Equal(316, data.GetProperty("tamanoBytes").GetInt64());
        Assert.Equal(DateTimeOffset.Parse(FechaOsm), data.GetProperty("fechaInstantaneaOsm").GetDateTimeOffset());
    }

    [Fact]
    public async Task The_graph_file_is_served_with_an_etag_and_honours_if_none_match()
    {
        await using var host = await RuteoHost.StartAsync();
        var token = await host.ConRoles(RolesAlerta.Cuadrilla);
        var response = await host.Host.Send(HttpMethod.Get, "/api/grafo/vigente/archivo", token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(File.ReadAllBytes(Fixtures.PathOf("dos_caminos")), await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("application/octet-stream", response.Content.Headers.ContentType?.MediaType);
        var etag = response.Headers.ETag;
        Assert.NotNull(etag);
        Assert.Equal("\"" + Fixtures.Archivo("dos_caminos").Suma + "\"", etag!.Tag);

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/grafo/vigente/archivo");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.IfNoneMatch.Add(etag);
        var notModified = await host.Host.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);
        Assert.Empty(await notModified.Content.ReadAsByteArrayAsync());

        var stale = new HttpRequestMessage(HttpMethod.Get, "/api/grafo/vigente/archivo");
        stale.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        stale.Headers.IfNoneMatch.Add(new EntityTagHeaderValue("\"otra-suma\""));
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Client.SendAsync(stale)).StatusCode);
    }

    // ---- Restricciones vigentes (PT-63) ----

    [Fact]
    public async Task Current_restrictions_list_tramo_tipo_factor_desde_hasta()
    {
        var desde = DateTimeOffset.FromUnixTimeSeconds(Ahora.AddHours(-1).ToUnixTimeSeconds());
        var hasta = desde.AddHours(3);
        await using var host = await RuteoHost.StartAsync(seed: r =>
        {
            r.Add(10, 60, RestrictionKind.Bloqueo, desde, hasta);
            r.Add(10, 61, RestrictionKind.Penalizacion, desde, null, factor: 2500);
            r.Add(10, 62, RestrictionKind.Bloqueo, desde.AddHours(-5), desde.AddHours(-4));  // ended
            r.Add(10, 62, RestrictionKind.Bloqueo, desde, null, activa: false);
            r.Add(99, 62, RestrictionKind.Bloqueo, desde, null);                             // another snapshot
        });
        var token = await host.ConRoles(RolesAlerta.Validador);
        var data = await RuteoHost.Data(await host.Host.Send(HttpMethod.Get, "/api/restricciones/vigentes", token));
        Assert.Equal(1, data.GetProperty("idArchivoGrafo").GetInt32());
        Assert.Equal(Fixtures.Archivo("dos_caminos").Suma, data.GetProperty("sha256").GetString());
        var items = data.GetProperty("restricciones").EnumerateArray().ToArray();
        Assert.Equal(2, items.Length);
        Assert.Equal(60, items[0].GetProperty("idTramo").GetInt64());
        Assert.Equal("Bloqueo", items[0].GetProperty("tipo").GetString());
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("factor").ValueKind);
        Assert.Equal(desde, items[0].GetProperty("desde").GetDateTimeOffset());
        Assert.Equal(hasta, items[0].GetProperty("hasta").GetDateTimeOffset());
        Assert.Equal(61, items[1].GetProperty("idTramo").GetInt64());
        Assert.Equal("Penalizacion", items[1].GetProperty("tipo").GetString());
        Assert.Equal(2500, items[1].GetProperty("factor").GetInt32());
        Assert.Equal(JsonValueKind.Null, items[1].GetProperty("hasta").ValueKind);

        var despues = Uri.EscapeDataString(hasta.AddMinutes(1).ToString("o"));
        var luego = await RuteoHost.Data(await host.Host.Send(HttpMethod.Get, "/api/restricciones/vigentes?desde=" + despues, token));
        Assert.Equal([61L], luego.GetProperty("restricciones").EnumerateArray().Select(i => i.GetProperty("idTramo").GetInt64()).ToArray());

        var invalida = await host.Host.Send(HttpMethod.Get, "/api/restricciones/vigentes?desde=ayer", token);
        Assert.Equal(HttpStatusCode.BadRequest, invalida.StatusCode);
        Assert.Equal("desde debe ser una fecha ISO 8601, por ejemplo 2026-12-09T12:00:00Z.", await AlertaHost.Detail(invalida));
    }

    [Fact]
    public async Task Out_of_coverage_points_with_osrm_stitch_rust_detour_inside_graph_and_keep_pure_osrm_far_away()
    {
        await using var host = await RuteoHost.StartAsync(seed: r => r.Add(10, 60, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1)));
        var token = await host.Ciudadano();

        // 1. Completely outside graph (never enters dos_caminos): pure OSRM with sinCoberturaIncidentes=true, coberturaParcial=false.
        var lejosA = (-17.7950, -63.1900);
        var lejosB = (-17.7950, -63.1700);
        var soloOsrm = await RuteoHost.Data(await host.Ruta(token, Cuerpo(lejosA, lejosB, RuteoHost.Linea(lejosA, lejosB))));
        Assert.Equal("osrm", soloOsrm.GetProperty("motor").GetString());
        Assert.Equal("Ruta", soloOsrm.GetProperty("resultado").GetString());
        Assert.True(soloOsrm.GetProperty("sinCoberturaIncidentes").GetBoolean());
        Assert.False(soloOsrm.GetProperty("coberturaParcial").GetBoolean());
        Assert.Equal("origen", soloOsrm.GetProperty("punto").GetString());
        Assert.InRange(soloOsrm.GetProperty("nearest_cm").GetInt64(), 25_001, 300_000);

        // 2. Origin inside graph, destination outside graph (east of node 51), OSRM passes over blocked segment 60:
        //    MUST stitch Rust alerta-core detour (segments 61 -> 62, avoiding 60) + OSRM outer leg!
        var destinoFuera = (-17.7800, -63.1700);
        var osrmPor60YFuera = RuteoHost.Linea(Origen, Nodo50, Nodo51, destinoFuera);
        var cosida = await RuteoHost.Data(await host.Ruta(token, Cuerpo(Origen, destinoFuera, osrmPor60YFuera)));
        Assert.Equal("grafo", cosida.GetProperty("motor").GetString());
        Assert.Equal("Ruta", cosida.GetProperty("resultado").GetString());
        Assert.True(cosida.GetProperty("sinCoberturaIncidentes").GetBoolean());
        Assert.True(cosida.GetProperty("coberturaParcial").GetBoolean());
        Assert.Equal("destino", cosida.GetProperty("punto").GetString());
        Assert.Equal([61L, 62L], RuteoHost.Tramos(cosida));
        var coords = cosida.GetProperty("ruta").GetProperty("geometria").GetProperty("coordinates").EnumerateArray()
            .Select(c => (Lon: c[0].GetDouble(), Lat: c[1].GetDouble())).ToArray();
        Assert.Contains((-63.179, -17.781), coords); // passes through node 52 (avoiding blocked 60)
        Assert.InRange(Math.Abs(coords[^1].Lat - destinoFuera.Item1) + Math.Abs(coords[^1].Lon - destinoFuera.Item2), 0, 1e-6);
    }

    [Fact]
    public async Task PreferirGrafo_uses_graph_inside_coverage_and_falls_back_to_osrm_outside_coverage()
    {
        await using var host = await RuteoHost.StartAsync(seed: r => r.Add(10, 61, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1)));
        var token = await host.Ciudadano();
        var linea = RuteoHost.Linea(Nodo50, Nodo51);

        var conGrafo = await RuteoHost.Data(await host.Ruta(token, new
        {
            origen = RuteoHost.Punto(Nodo50.Lat, Nodo50.Lon),
            destino = RuteoHost.Punto(Nodo51.Lat, Nodo51.Lon),
            osrm = linea,
            canal = "App",
            preferirGrafo = true
        }));
        Assert.Equal("grafo", conGrafo.GetProperty("motor").GetString());
        Assert.Equal("Ruta", conGrafo.GetProperty("resultado").GetString());
        Assert.False(conGrafo.GetProperty("sinCoberturaIncidentes").GetBoolean());

        // Completely outside graph -> falls back to pure OSRM with sinCoberturaIncidentes=true.
        var lejosA = (-17.7950, -63.1900);
        var lejosB = (-17.7950, -63.1700);
        var fueraConOsrm = await RuteoHost.Data(await host.Ruta(token, new
        {
            origen = RuteoHost.Punto(lejosA.Item1, lejosA.Item2),
            destino = RuteoHost.Punto(lejosB.Item1, lejosB.Item2),
            osrm = RuteoHost.Linea(lejosA, lejosB),
            canal = "App",
            preferirGrafo = true
        }));
        Assert.Equal("osrm", fueraConOsrm.GetProperty("motor").GetString());
        Assert.Equal("Ruta", fueraConOsrm.GetProperty("resultado").GetString());
        Assert.True(fueraConOsrm.GetProperty("sinCoberturaIncidentes").GetBoolean());
        Assert.False(fueraConOsrm.GetProperty("coberturaParcial").GetBoolean());
    }

    [Fact]
    public async Task An_osrm_route_crossing_a_blocked_segment_perpendicularly_is_replaced_by_the_graph_route()
    {
        await using var host = await RuteoHost.StartAsync(seed: r => r.Add(10, 60, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1)));
        var osrmCruce = RuteoHost.Linea(Origen, (-17.7803, -63.179), (-17.7797, -63.179), Destino);
        var data = await RuteoHost.Data(await host.Ruta(await host.Ciudadano(), Cuerpo(Origen, Destino, osrmCruce)));
        Assert.Equal("grafo", data.GetProperty("motor").GetString());
        Assert.Equal("Ruta", data.GetProperty("resultado").GetString());
        Assert.Equal([61L, 62L], RuteoHost.Tramos(data));
    }
}
