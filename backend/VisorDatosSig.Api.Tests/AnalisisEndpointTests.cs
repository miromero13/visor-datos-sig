using System.Globalization;
using System.Net;
using System.Text.Json;
using AlertaCore;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Etapa 9 (T25): GET /api/public/servicios, GET /api/public/accesibilidad, GET /api/analisis/accesibilidad,
/// POST/GET /api/analisis/escenarios, GET /api/analisis/concentracion and GET /api/analisis/susceptibilidad over the
/// grilla fixture graph (engine/fixtures/equivalence) through the real native library. Synthetic data only.
/// </summary>
public sealed class AnalisisEndpointTests
{
    private const string Bbox = "-63.181,-17.786,-63.174,-17.779";
    private static readonly ulong PlazaRes9 = 0x0898_b221_a42f_ffffUL;

    private static object Escenario(params object[] tramos) => new { nombre = "Corte de prueba", tramos };
    private static object Bloqueo(long idTramo) => new { idTramo, tipo = "Bloqueo", factor = (int?)null };
    private static object Penalizacion(long idTramo, int factor) => new { idTramo, tipo = "Penalizacion", factor };

    // ---- Matriz de acceso (plan §8) ----

    public static TheoryData<string, string> RutasEquipo => new()
    {
        { "GET", "/api/analisis/accesibilidad?servicio=Hospital" },
        { "GET", "/api/analisis/escenarios" },
        { "POST", "/api/analisis/escenarios" },
        { "GET", "/api/analisis/concentracion?desde=2026-11-01T00:00:00Z&hasta=2026-12-01T00:00:00Z" },
        { "GET", "/api/analisis/susceptibilidad?bbox=" + Bbox },
    };

    [Theory]
    [MemberData(nameof(RutasEquipo))]
    public async Task Analysis_endpoints_admit_only_validators_and_administrators(string metodo, string ruta)
    {
        await using var host = await AnalisisHost.StartAsync();
        var method = new HttpMethod(metodo);
        object? body = metodo == "POST" ? Escenario(Bloqueo(2)) : null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(method, ruta, null, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(method, ruta, await host.Ciudadano(), body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(method, ruta, await host.ConRoles(RolesAlerta.Cuadrilla), body)).StatusCode);
        Assert.True((await host.Host.Send(method, ruta, await host.ConRoles(RolesAlerta.Validador), body)).IsSuccessStatusCode);
        Assert.True((await host.Host.Send(method, ruta, await host.ConRoles(RolesAlerta.Administrador), body)).IsSuccessStatusCode);
    }

    [Theory]
    [InlineData("/api/public/servicios")]
    [InlineData("/api/public/accesibilidad?servicio=Hospital")]
    public async Task Public_endpoints_are_anonymous(string ruta)
    {
        await using var host = await AnalisisHost.StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await host.Get(ruta)).StatusCode);
    }

    // ---- Servicios (D8) ----

    [Fact]
    public async Task Public_services_carry_source_and_date_and_support_type_filtering()
    {
        await using var host = await AnalisisHost.StartAsync(servicios: s =>
        {
            s.Filas.Add(AnalisisHost.Servicio(1, "Hospital", AnalisisHost.PuntoA, "Hospital A"));
            s.Filas.Add(AnalisisHost.Servicio(2, "Bomberos", AnalisisHost.PuntoB, "Bomberos B"));
            s.Filas.Add(AnalisisHost.Servicio(3, "Clinica", AnalisisHost.PuntoB, "Clínica C"));
        });
        var data = await AnalisisHost.Data(await host.Get("/api/public/servicios"));
        var items = data.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(3, items.Length);
        var hospital = items[0];
        Assert.Equal("1", hospital.GetProperty("id").GetString());
        Assert.Equal("Hospital", hospital.GetProperty("tipo").GetString());
        Assert.Equal("Hospital A", hospital.GetProperty("nombre").GetString());
        Assert.Equal(AnalisisHost.PuntoA.Lat, hospital.GetProperty("lat").GetDouble());
        Assert.Equal(AnalisisHost.PuntoA.Lon, hospital.GetProperty("lon").GetDouble());
        Assert.Equal(AnalisisHost.FuenteOsm, hospital.GetProperty("fuente").GetString());
        Assert.Equal(DateTimeOffset.Parse(AnalisisHost.FechaServicios, CultureInfo.InvariantCulture), hospital.GetProperty("fecha").GetDateTimeOffset());
        Assert.Equal("N1001", hospital.GetProperty("osm").GetString());
        Assert.Equal("Clinica", items[1].GetProperty("tipo").GetString());
        Assert.Equal("Bomberos", items[2].GetProperty("tipo").GetString());
        Assert.Equal(AnalisisHost.FuenteOsm, data.GetProperty("fuente").GetString());
        Assert.Equal(DateTimeOffset.Parse(AnalisisHost.FechaServicios, CultureInfo.InvariantCulture), data.GetProperty("fecha").GetDateTimeOffset());

        var filtrados = await AnalisisHost.Data(await host.Get("/api/public/servicios?tipos=Hospital,Bomberos"));
        Assert.Equal(["Hospital", "Bomberos"], filtrados.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("tipo").GetString()));
    }

    [Fact]
    public async Task Without_loaded_services_the_list_is_empty_and_says_why()
    {
        await using var host = await AnalisisHost.StartAsync(servicios: _ => { });
        var data = await AnalisisHost.Data(await host.Get("/api/public/servicios"));
        Assert.Empty(data.GetProperty("items").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("fecha").ValueKind);
        Assert.Contains("alerta-build servicios", data.GetProperty("nota").GetString());
    }

    // ---- Accesibilidad pública (E9.1, D8) ----

    [Fact]
    public async Task Public_accessibility_gives_minutes_per_hexagon_with_difference_population_source_and_date()
    {
        // Penalties (D39, ×5) on the two segments that leave the hospital's corner of the grid.
        await using var host = await AnalisisHost.StartAsync(seed: r =>
        {
            r.Add(10, 1, RestrictionKind.Penalizacion, DateTimeOffset.UtcNow.AddHours(-1), null, factor: 5000);
            r.Add(10, 31, RestrictionKind.Penalizacion, DateTimeOffset.UtcNow.AddHours(-1), null, factor: 5000);
        });
        host.Hexagonos.Filas.Add(new PoblacionHex(unchecked((long)0x0898_b221_a093_ffffUL), 120.5m, "WorldPop R2025A", new DateOnly(2025, 9, 1)));
        var response = await host.Get("/api/public/accesibilidad?servicio=Hospital");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await AnalisisHost.Data(response);
        Assert.Equal("Actual", data.GetProperty("escenario").GetString());
        Assert.Equal("Hospital", data.GetProperty("servicio").GetString());
        var features = data.GetProperty("hexagonos").GetProperty("features").EnumerateArray().ToArray();
        Assert.Equal(7, features.Length);
        var cambio = false;
        foreach (var f in features)
        {
            Assert.Equal("Polygon", f.GetProperty("geometry").GetProperty("type").GetString());
            Assert.Equal(7, f.GetProperty("geometry").GetProperty("coordinates")[0].GetArrayLength());
            var p = f.GetProperty("properties");
            var minutos = p.GetProperty("minutos");
            var baseMin = p.GetProperty("minutosBase");
            if (minutos.ValueKind == JsonValueKind.Number && baseMin.ValueKind == JsonValueKind.Number)
            {
                Assert.Equal((long)Math.Ceiling(p.GetProperty("costoMs").GetInt64() / 60000.0), minutos.GetInt64());
                Assert.Equal(minutos.GetInt32() - baseMin.GetInt32(), p.GetProperty("diferenciaMinutos").GetInt32());
                Assert.True(minutos.GetInt32() >= baseMin.GetInt32(), "a penalty never makes a hexagon closer");
                cambio |= p.GetProperty("costoMs").GetInt64() != p.GetProperty("costoMsBase").GetInt64();
            }
            var poblacion = p.GetProperty("poblacion");
            if (p.GetProperty("idHex").GetString() == "898b221a093ffff") Assert.Equal(120.5m, poblacion.GetDecimal());
            else Assert.Equal(JsonValueKind.Null, poblacion.ValueKind);
        }
        Assert.True(cambio, "the active penalties change some hexagon");

        var fuentes = data.GetProperty("fuentes");
        Assert.Equal(AnalisisHost.FuenteOsm, fuentes.GetProperty("servicios").GetProperty("fuente").GetString());
        Assert.Equal(DateTimeOffset.Parse(AnalisisHost.FechaServicios, CultureInfo.InvariantCulture), fuentes.GetProperty("servicios").GetProperty("fecha").GetDateTimeOffset());
        Assert.Equal(DateTimeOffset.Parse("2025-12-08T00:00:00Z", CultureInfo.InvariantCulture), fuentes.GetProperty("red").GetProperty("fecha").GetDateTimeOffset());
        Assert.Contains("OpenStreetMap", fuentes.GetProperty("red").GetProperty("fuente").GetString());
        Assert.Equal("WorldPop R2025A", fuentes.GetProperty("poblacion").GetProperty("fuente").GetString());
        Assert.Equal("2025-09-01", fuentes.GetProperty("poblacion").GetProperty("fecha").GetString());
        Assert.Contains("restricciones", fuentes.GetProperty("restricciones").GetProperty("fuente").GetString());
        var resumen = data.GetProperty("resumen");
        Assert.Equal(1, resumen.GetProperty("serviciosEnRed").GetInt32());
        Assert.Equal(0, resumen.GetProperty("serviciosFueraDeRed").GetInt32());
        Assert.True(data.GetProperty("calculo").GetProperty("ms").GetDouble() >= 0);
    }

    [Fact]
    public async Task Accessibility_validates_service_type_and_bbox_and_filters_by_bbox()
    {
        await using var host = await AnalisisHost.StartAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Get("/api/public/accesibilidad")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Get("/api/public/accesibilidad?servicio=Hidrante")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Get("/api/public/accesibilidad?servicio=Desconocido")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Get("/api/public/accesibilidad?servicio=Policia")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Get("/api/public/accesibilidad?servicio=Clinica")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Get("/api/public/accesibilidad?servicio=Hospital&bbox=1,2,3")).StatusCode);
        var todo = await AnalisisHost.Data(await host.Get("/api/public/accesibilidad?servicio=Bomberos"));
        var (center, _) = AlertaH3.CellBoundary(0x0898_b221_a093_ffffUL);
        var lat = center.LatE7 / 1e7;
        var lon = center.LonE7 / 1e7;
        var caja = string.Create(CultureInfo.InvariantCulture, $"{lon - 0.0005},{lat - 0.0005},{lon + 0.0005},{lat + 0.0005}");
        var parte = await AnalisisHost.Data(await host.Get("/api/public/accesibilidad?servicio=Bomberos&bbox=" + caja));
        Assert.Equal(7, AnalisisHost.Costos(todo).Length);
        Assert.Equal(["898b221a093ffff"], AnalisisHost.Costos(parte).Select(c => c.IdHex));
    }

    [Fact]
    public async Task Without_a_graph_accessibility_answers_503()
    {
        await using var host = await AnalisisHost.StartAsync(grafo: null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await host.Get("/api/public/accesibilidad?servicio=Hospital")).StatusCode);
    }

    // ---- Caché Base/Actual (grafo, restricciones, servicios) ----

    [Fact]
    public async Task Actual_is_cached_until_restrictions_change()
    {
        await using var host = await AnalisisHost.StartAsync();
        var primero = await AnalisisHost.Data(await host.Get("/api/public/accesibilidad?servicio=Hospital"));
        Assert.False(primero.GetProperty("calculo").GetProperty("enCache").GetBoolean());
        var segundo = await AnalisisHost.Data(await host.Get("/api/public/accesibilidad?servicio=Hospital"));
        Assert.True(segundo.GetProperty("calculo").GetProperty("enCache").GetBoolean());
        Assert.Equal(AnalisisHost.Costos(primero), AnalisisHost.Costos(segundo));

        await host.Ruteo.Gestion.AgregarAsync(new NuevaRestriccion(1, RestrictionKind.Bloqueo, null, DateTimeOffset.UtcNow.AddMinutes(-1), null));
        await host.Ruteo.Gestion.AgregarAsync(new NuevaRestriccion(31, RestrictionKind.Bloqueo, null, DateTimeOffset.UtcNow.AddMinutes(-1), null));
        var tercero = await AnalisisHost.Data(await host.Get("/api/public/accesibilidad?servicio=Hospital"));
        Assert.False(tercero.GetProperty("calculo").GetProperty("enCache").GetBoolean());
        Assert.NotEqual(AnalisisHost.Costos(primero), AnalisisHost.Costos(tercero));
        // The base scenario ignores restrictions: same as the first Actual (no restrictions then) and still cached.
        var baseData = await AnalisisHost.Data(await host.Get("/api/analisis/accesibilidad?escenario=Base&servicio=Hospital", await host.ConRoles(RolesAlerta.Validador)));
        Assert.Equal(AnalisisHost.Costos(primero), AnalisisHost.Costos(baseData));
        Assert.True(baseData.GetProperty("calculo").GetProperty("enCache").GetBoolean());
    }

    // ---- Umbral (configurable y justificado; sin valor por defecto) ----

    [Fact]
    public async Task Without_a_configured_threshold_the_population_indicator_is_null_and_says_so()
    {
        await using var host = await AnalisisHost.StartAsync();
        host.Hexagonos.Filas.Add(new PoblacionHex(unchecked((long)0x0898_b221_a093_ffffUL), 10m, "WorldPop R2025A", new DateOnly(2025, 9, 1)));
        var data = await AnalisisHost.Data(await host.Get("/api/analisis/accesibilidad?servicio=Hospital", await host.ConRoles(RolesAlerta.Validador)));
        var umbral = data.GetProperty("umbral");
        Assert.Equal(JsonValueKind.Null, umbral.GetProperty("minutos").ValueKind);
        Assert.Equal(JsonValueKind.Null, umbral.GetProperty("poblacionSobreUmbral").ValueKind);
        Assert.Contains("Analisis__UmbralMinutos", umbral.GetProperty("nota").GetString());
    }

    [Fact]
    public async Task A_threshold_without_justification_is_not_applied()
    {
        await using var host = await AnalisisHost.StartAsync(settings: new Dictionary<string, string?> { ["Analisis:UmbralMinutos"] = "1" });
        var data = await AnalisisHost.Data(await host.Get("/api/analisis/accesibilidad?servicio=Hospital", await host.ConRoles(RolesAlerta.Validador)));
        Assert.Equal(JsonValueKind.Null, data.GetProperty("umbral").GetProperty("minutos").ValueKind);
        Assert.Contains("Analisis__UmbralJustificacion", data.GetProperty("umbral").GetProperty("nota").GetString());
    }

    [Fact]
    public async Task A_configured_threshold_sums_the_population_over_it()
    {
        await using var host = await AnalisisHost.StartAsync(settings: new Dictionary<string, string?>
        {
            ["Analisis:UmbralMinutos"] = "1",
            ["Analisis:UmbralJustificacion"] = "Prueba: umbral sintético"
        });
        // The 7 res-9 cells of the grilla graph (accesibilidad-base of engine/fixtures/equivalence/grilla.json), 100 people each.
        string[] celdasGrilla = ["898b221a093ffff", "898b221a09bffff", "898b221a42bffff", "898b221a463ffff", "898b221a467ffff", "898b221a46fffff", "898b221a477ffff"];
        foreach (var hex in celdasGrilla)
            host.Hexagonos.Filas.Add(new PoblacionHex(long.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture), 100m, "WorldPop R2025A", new DateOnly(2025, 9, 1)));
        // A populated cell without road nodes has no minutes: counted apart, never as reached.
        host.Hexagonos.Filas.Add(new PoblacionHex(unchecked((long)PlazaRes9), 7m, "WorldPop R2025A", new DateOnly(2025, 9, 1)));
        var data = await AnalisisHost.Data(await host.Get("/api/analisis/accesibilidad?servicio=Bomberos", await host.ConRoles(RolesAlerta.Validador)));
        var celdas = data.GetProperty("hexagonos").GetProperty("features").EnumerateArray().Select(f => f.GetProperty("properties")).ToArray();
        Assert.Equal(celdasGrilla, celdas.Select(p => p.GetProperty("idHex").GetString()));
        var lejos = celdas.Count(p => p.GetProperty("minutos").ValueKind == JsonValueKind.Number && p.GetProperty("minutos").GetInt32() > 1);
        Assert.InRange(lejos, 1, 6);
        var poblacion = 100m * lejos;
        var umbral = data.GetProperty("umbral");
        Assert.Equal(1, umbral.GetProperty("minutos").GetDouble());
        Assert.Equal("Prueba: umbral sintético", umbral.GetProperty("justificacion").GetString());
        Assert.Equal(poblacion, umbral.GetProperty("poblacionSobreUmbral").GetDecimal());
        Assert.Equal(0m, umbral.GetProperty("poblacionSinRuta").GetDecimal());
        Assert.Equal(7m, umbral.GetProperty("poblacionSinDato").GetDecimal());
    }

    // ---- Escenarios (Mesa) ----

    [Fact]
    public async Task Saving_a_simulated_scenario_persists_it_and_returns_the_same_results_later()
    {
        await using var host = await AnalisisHost.StartAsync();
        var token = await host.ConRoles(RolesAlerta.Validador);
        var response = await host.Post("/api/analisis/escenarios", Escenario(Bloqueo(2), Penalizacion(8, 5000)), token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var data = await AnalisisHost.Data(response);
        var escenario = data.GetProperty("escenario");
        var id = escenario.GetProperty("id").GetInt32();
        Assert.Equal($"/api/analisis/accesibilidad?escenario={id}", response.Headers.Location?.OriginalString.Split('&')[0]);
        Assert.Equal("Simulado", escenario.GetProperty("tipo").GetString());
        Assert.Equal("Corte de prueba", escenario.GetProperty("nombre").GetString());
        Assert.Equal(2, escenario.GetProperty("tramos").GetArrayLength());
        Assert.Equal(5000, escenario.GetProperty("tramos")[1].GetProperty("factor").GetInt32());
        Assert.Equal(10, escenario.GetProperty("grafo").GetProperty("idInstantanea").GetInt32());
        var resultados = data.GetProperty("resultados");
        var hospital = AnalisisHost.Costos(resultados.GetProperty("Hospital"));
        Assert.Equal(7, hospital.Length);
        Assert.Equal(7, AnalisisHost.Costos(resultados.GetProperty("Bomberos")).Length);

        var guardado = Assert.Single(host.Escenarios.Escenarios);
        Assert.Equal("Simulado", guardado.Tipo);
        Assert.Equal([2L, 8L], guardado.Tramos.Select(t => t.IdTramo));
        // 4 accessibility service types (Hospital, Clinica, Bomberos, Policia) × 7 cells.
        Assert.Equal(28, host.Escenarios.Resultados.Count);

        var lista = await AnalisisHost.Data(await host.Get("/api/analisis/escenarios", token));
        var item = Assert.Single(lista.GetProperty("items").EnumerateArray());
        Assert.Equal(id, item.GetProperty("id").GetInt32());
        Assert.Equal(2, item.GetProperty("cantidadTramos").GetInt32());

        var leido = await AnalisisHost.Data(await host.Get($"/api/analisis/accesibilidad?escenario={id}&servicio=Hospital", token));
        Assert.Equal(id, leido.GetProperty("idEscenario").GetInt32());
        Assert.Equal("Simulado", leido.GetProperty("escenario").GetString());
        Assert.Equal(hospital, AnalisisHost.Costos(leido));
        // Same graph and services as the current base: the difference is reported.
        Assert.Contains(leido.GetProperty("hexagonos").GetProperty("features").EnumerateArray(),
            f => f.GetProperty("properties").GetProperty("diferenciaMinutos").ValueKind == JsonValueKind.Number);
    }

    [Fact]
    public async Task Invalid_scenarios_are_rejected_without_saving()
    {
        await using var host = await AnalisisHost.StartAsync();
        var token = await host.ConRoles(RolesAlerta.Validador);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Post("/api/analisis/escenarios", new { nombre = "x" }, token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Post("/api/analisis/escenarios", Escenario(Penalizacion(8, 500)), token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Post("/api/analisis/escenarios", Escenario(new { idTramo = 8, tipo = "Corte" }), token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Post("/api/analisis/escenarios", Escenario(new { idTramo = 8, tipo = "Bloqueo", factor = 2000 }), token)).StatusCode);
        var desconocido = await host.Post("/api/analisis/escenarios", Escenario(Bloqueo(999_999)), token);
        Assert.Equal(HttpStatusCode.BadRequest, desconocido.StatusCode);
        Assert.Contains("999999", await AlertaHost.Detail(desconocido));
        Assert.Equal(HttpStatusCode.NotFound, (await host.Get("/api/analisis/accesibilidad?escenario=42&servicio=Hospital", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Get("/api/analisis/accesibilidad?escenario=Otro&servicio=Hospital", token)).StatusCode);
        Assert.Empty(host.Escenarios.Escenarios);
    }

    // ---- Concentración Gi* (E9.2) ----

    [Fact]
    public async Task Concentration_returns_significant_cells_with_z_and_p_and_no_causal_wording()
    {
        await using var host = await AnalisisHost.StartAsync();
        foreach (var cell in AlertaH3.GridDisk(PlazaRes9, 3))
            host.Hexagonos.Filas.Add(new PoblacionHex(unchecked((long)cell), 1m, "WorldPop R2025A", new DateOnly(2025, 9, 1)));
        foreach (var cell in AlertaH3.GridDisk(PlazaRes9, 1)) host.Conteos.Conteos.Add(new ConteoCelda(unchecked((long)cell), 5));
        host.Conteos.Conteos.Add(new ConteoCelda(unchecked((long)AlertaH3.Cell(-17.5, -63.0, 9)), 3));
        var token = await host.ConRoles(RolesAlerta.Validador);
        var response = await host.Get("/api/analisis/concentracion?desde=2026-11-01T00:00:00Z&hasta=2026-12-01T00:00:00Z&categoria=transitovias&tipo=4", token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var filtro = Assert.Single(host.Conteos.Filtros);
        Assert.Equal(new FiltroConcentracion(DateTimeOffset.Parse("2026-11-01T00:00:00Z", CultureInfo.InvariantCulture), DateTimeOffset.Parse("2026-12-01T00:00:00Z", CultureInfo.InvariantCulture), CategoriasIncidente.TransitoVias, 4), filtro);
        var data = await AnalisisHost.Data(response);
        Assert.Equal(35, data.GetProperty("reportes").GetInt32());
        Assert.Equal(3, data.GetProperty("reportesFueraDelArea").GetInt32());
        Assert.True(data.GetProperty("celdasAnalizadas").GetInt32() >= 37);
        Assert.Equal(1, data.GetProperty("anillos").GetInt32());
        Assert.Equal(0.05, data.GetProperty("alfa").GetDouble());
        var zonas = data.GetProperty("zonas").GetProperty("features").EnumerateArray().ToArray();
        Assert.NotEmpty(zonas);
        var centro = Assert.Single(zonas, z => z.GetProperty("properties").GetProperty("idHex").GetString() == AnalisisHost.Hex(PlazaRes9));
        var p = centro.GetProperty("properties");
        Assert.Equal(5, p.GetProperty("reportes").GetInt32());
        Assert.True(p.GetProperty("z").GetDouble() > 3);
        Assert.InRange(p.GetProperty("p").GetDouble(), 0, 0.05);
        Assert.Equal("Alta", p.GetProperty("concentracion").GetString());
        Assert.Equal("Polygon", centro.GetProperty("geometry").GetProperty("type").GetString());
        Assert.All(zonas, z => Assert.InRange(z.GetProperty("properties").GetProperty("p").GetDouble(), 0, 0.05));
        var texto = data.GetProperty("aviso").GetString()!;
        Assert.Contains("no indican causa", texto);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("causado", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("provoca", json, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("/api/analisis/concentracion")]
    [InlineData("/api/analisis/concentracion?desde=2026-12-01T00:00:00Z&hasta=2026-11-01T00:00:00Z")]
    [InlineData("/api/analisis/concentracion?desde=ayer&hasta=2026-11-01T00:00:00Z")]
    [InlineData("/api/analisis/concentracion?desde=2026-11-01T00:00:00Z&hasta=2026-12-01T00:00:00Z&categoria=Otra")]
    [InlineData("/api/analisis/concentracion?desde=2026-11-01T00:00:00Z&hasta=2026-12-01T00:00:00Z&tipo=x")]
    public async Task Concentration_validates_window_and_filters(string ruta)
    {
        await using var host = await AnalisisHost.StartAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Get(ruta, await host.ConRoles(RolesAlerta.Validador))).StatusCode);
        Assert.Empty(host.Conteos.Filtros);
    }

    [Fact]
    public async Task Concentration_without_reports_returns_no_zones_and_says_so()
    {
        await using var host = await AnalisisHost.StartAsync();
        var data = await AnalisisHost.Data(await host.Get("/api/analisis/concentracion?desde=2026-11-01T00:00:00Z&hasta=2026-12-01T00:00:00Z", await host.ConRoles(RolesAlerta.Validador)));
        Assert.Empty(data.GetProperty("zonas").GetProperty("features").EnumerateArray());
        Assert.Equal(0, data.GetProperty("reportes").GetInt32());
        Assert.Contains("No hay reportes", data.GetProperty("nota").GetString());
    }

    // ---- Susceptibilidad (E9.3) ----

    [Fact]
    public async Task Susceptibility_returns_index_class_and_model_version_with_geometry_never_prediction()
    {
        await using var host = await AnalisisHost.StartAsync();
        host.Susceptibilidad.Filas.Add((10, new SusceptibilidadFila(1, "ahp-1", 0.7123m, "Alta", "OSM + Sentinel-2 + GLO-30", new DateOnly(2026, 12, 9))));
        host.Susceptibilidad.Filas.Add((10, new SusceptibilidadFila(2, "ahp-1", 0.2m, "Muy baja", "OSM + Sentinel-2 + GLO-30", new DateOnly(2026, 12, 9))));
        host.Susceptibilidad.Filas.Add((99, new SusceptibilidadFila(3, "ahp-1", 0.9m, "Muy alta", "otra instantánea", new DateOnly(2026, 12, 9))));
        var token = await host.ConRoles(RolesAlerta.Validador);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Get("/api/analisis/susceptibilidad", token)).StatusCode);
        var response = await host.Get("/api/analisis/susceptibilidad?bbox=" + Bbox, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await AnalisisHost.Data(response);
        var features = data.GetProperty("tramos").GetProperty("features").EnumerateArray().ToArray();
        Assert.Equal([1L, 2L], features.Select(f => f.GetProperty("properties").GetProperty("idTramo").GetInt64()));
        var p = features[0].GetProperty("properties");
        Assert.Equal(0.7123m, p.GetProperty("indice").GetDecimal());
        Assert.Equal("Alta", p.GetProperty("clase").GetString());
        Assert.Equal("ahp-1", p.GetProperty("versionModelo").GetString());
        Assert.Equal("LineString", features[0].GetProperty("geometry").GetProperty("type").GetString());
        Assert.Equal("ahp-1", data.GetProperty("versionModelo").GetString());
        Assert.Equal("OSM + Sentinel-2 + GLO-30", data.GetProperty("fuente").GetString());
        Assert.Equal("2026-12-09", data.GetProperty("fechaModelo").GetString());
        Assert.Contains("índice de susceptibilidad", data.GetProperty("nota").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("predicci", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Susceptibility_not_loaded_for_the_current_snapshot_says_so()
    {
        await using var host = await AnalisisHost.StartAsync();
        var data = await AnalisisHost.Data(await host.Get("/api/analisis/susceptibilidad?bbox=" + Bbox, await host.ConRoles(RolesAlerta.Validador)));
        Assert.Empty(data.GetProperty("tramos").GetProperty("features").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("versionModelo").ValueKind);
        Assert.Contains("SusceptibilidadTramo", data.GetProperty("nota").GetString());
    }
}
