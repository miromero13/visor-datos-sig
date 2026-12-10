using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AlertaCore;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// S32, contract C8: <c>POST /api/rutas</c> never answers a route that was not checked against the active blocks. When a
/// block-free route cannot be guaranteed it answers 409 problem+json with <c>codigo: "SinRutaSegura"</c>; the graph and the
/// active restrictions are downloadable by any signed-in Alerta account (offline routing for citizens too).
/// Synthetic graphs of engine/fixtures/equivalence only (test data, never real data).
/// </summary>
public sealed class RuteoRutaSeguraTests
{
    private const string Mensaje = "No pudimos calcular una ruta que evite las calles bloqueadas. Probá de nuevo en un momento.";

    // dos_caminos: 50 (-17.78, -63.18) —60— 51 (-17.78, -63.178); 50 —61— 52 (-17.781, -63.179) —62— 51.
    private static readonly (double Lat, double Lon) Nodo50 = (-17.78, -63.18);
    private static readonly (double Lat, double Lon) Nodo51 = (-17.78, -63.178);
    private static readonly (double Lat, double Lon) Destino62 = (-17.7801, -63.1781);  // on 62, 10 % from node 51

    // grilla: 6 × 6 nodes, rows at lat -17.780 … -17.785 (0.001°), columns at lon -63.180 … -63.175 (0.001°).
    // Horizontal segment (row r, from column c to c+1) = r*5 + c + 1; vertical segment (column c, row r to r+1) = 31 + r*6 + c.
    private const double LonColumna3 = -63.177;
    private static long Vertical(int fila, int columna) => 31 + fila * 6 + columna;

    private static DateTimeOffset Ahora => DateTimeOffset.UtcNow;

    private static object Cuerpo((double Lat, double Lon) o, (double Lat, double Lon) d, object? osrm, bool? preferirGrafo = null) =>
        preferirGrafo is null
            ? new { origen = RuteoHost.Punto(o.Lat, o.Lon), destino = RuteoHost.Punto(d.Lat, d.Lon), osrm, canal = "Web" }
            : new { origen = RuteoHost.Punto(o.Lat, o.Lon), destino = RuteoHost.Punto(d.Lat, d.Lon), osrm, canal = "Web", preferirGrafo };

    private static async Task AssertSinRutaSegura(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(409, problem.GetProperty("status").GetInt32());
        Assert.Equal(Mensaje, problem.GetProperty("detail").GetString());
        Assert.Equal("SinRutaSegura", problem.GetProperty("codigo").GetString());
        Assert.False(problem.TryGetProperty("data", out _));
    }

    private static (double Lon, double Lat)[] Coordenadas(JsonElement data) =>
        data.GetProperty("ruta").GetProperty("geometria").GetProperty("coordinates").EnumerateArray()
            .Select(c => (c[0].GetDouble(), c[1].GetDouble())).ToArray();

    // ---- SoloOsrm outcomes are 409 SinRutaSegura (C8) ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_osrm_leg_whose_every_network_point_is_blocked_answers_409_SinRutaSegura(bool preferirGrafo)
    {
        // Every segment is blocked: no point of the OSRM line reaches a free segment, so nothing can be routed in the
        // graph; the OSRM line runs along blocked 60 and must never be answered as a route.
        await using var host = await RuteoHost.StartAsync(seed: r =>
        {
            foreach (var tramo in new long[] { 60, 61, 62 }) r.Add(10, tramo, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1));
        });
        var oeste = (-17.78, -63.19);
        var este = (-17.78, -63.17);
        var response = await host.Ruta(await host.Ciudadano(), Cuerpo(oeste, este, RuteoHost.Linea(oeste, Nodo50, Nodo51, este), preferirGrafo ? true : null));

        await AssertSinRutaSegura(response);
        var fila = Assert.Single(host.Rutas.Filas);
        Assert.Equal(("Web", "grafo", "SinRutaSegura"), (fila.Canal, fila.Motor, fila.Resultado));
    }

    [Fact]
    public async Task An_osrm_leg_touching_the_network_at_a_single_free_point_and_crossing_a_block_answers_409()
    {
        // With a 20 m snap only the midpoint of 62 is a free network point of this line (SE → NW across 62 and then across
        // blocked 60): the hybrid router cannot build an in-network part and the line crosses 60.
        await using var host = await RuteoHost.StartAsync(
            settings: new Dictionary<string, string?> { ["Ruteo:MaxAjusteMetros"] = "20" },
            seed: r =>
            {
                r.Add(10, 60, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1));
                r.Add(10, 61, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1));
            });
        var sureste = (-17.7845, -63.1745);
        var medio62 = (-17.7805, -63.1785);
        var noroeste = (-17.7765, -63.1825);
        var response = await host.Ruta(await host.Ciudadano(), Cuerpo(sureste, noroeste, RuteoHost.Linea(sureste, medio62, noroeste), preferirGrafo: true));

        await AssertSinRutaSegura(response);
        Assert.Equal("SinRutaSegura", Assert.Single(host.Rutas.Filas).Resultado);
    }

    [Fact]
    public async Task A_stitch_whose_osrm_leg_runs_along_a_blocked_segment_outside_the_graph_part_answers_409()
    {
        // geometria: 4 (-17.782, -63.18) —9 (one way 4→1)— 1 (-17.78, -63.18) —7— 2 —8— 3. 9 is blocked; with a 20 m snap
        // the OSRM line runs along 9 (no free segment near it) before reaching free 7 at node 1: that leg is raw OSRM over
        // a blocked street, so the stitched route cannot be answered.
        await using var host = await RuteoHost.StartAsync("geometria",
            settings: new Dictionary<string, string?> { ["Ruteo:MaxAjusteMetros"] = "20" },
            seed: r => r.Add(10, 9, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1)));
        var origen = (-17.79, -63.18);
        var destino = (-17.7798, -63.177);
        var osrm = RuteoHost.Linea(origen, (-17.782, -63.18), (-17.781, -63.1803), (-17.78, -63.18), (-17.7798, -63.179), (-17.7802, -63.178), destino);
        var response = await host.Ruta(await host.Ciudadano(), Cuerpo(origen, destino, osrm, preferirGrafo: true));

        await AssertSinRutaSegura(response);
        Assert.Equal(("grafo", "SinRutaSegura"), (Assert.Single(host.Rutas.Filas).Motor, Assert.Single(host.Rutas.Filas).Resultado));
    }

    // ---- Preserved: checked outcomes keep their 200 answers ----

    [Fact]
    public async Task An_osrm_line_far_from_every_block_is_still_answered_as_checked_osrm()
    {
        await using var host = await RuteoHost.StartAsync(seed: r => r.Add(10, 60, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1)));
        var lejosA = (-17.7950, -63.1900);
        var lejosB = (-17.7950, -63.1700);
        var data = await RuteoHost.Data(await host.Ruta(await host.Ciudadano(), Cuerpo(lejosA, lejosB, RuteoHost.Linea(lejosA, lejosB), preferirGrafo: true)));
        Assert.Equal(("osrm", "Ruta"), (data.GetProperty("motor").GetString(), data.GetProperty("resultado").GetString()));
        Assert.Equal(JsonValueKind.Null, data.GetProperty("ruta").ValueKind);
        Assert.Equal(("osrm", "Ruta"), (Assert.Single(host.Rutas.Filas).Motor, Assert.Single(host.Rutas.Filas).Resultado));
    }

    [Fact]
    public async Task A_stitch_with_no_way_around_the_block_stays_SinRuta_without_a_line()
    {
        // geometria with 7 blocked: from the one-way 9 there is no way to 8; the in-network part is SinRuta (checked).
        await using var host = await RuteoHost.StartAsync("geometria", seed: r => r.Add(10, 7, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1)));
        var origen = (-17.7900, -63.1800);
        var destino = (-17.7818, -63.17584);
        var osrm = RuteoHost.Linea(origen, (-17.782, -63.18), (-17.78, -63.18), (-17.78, -63.176), destino);
        var response = await host.Ruta(await host.Ciudadano(), Cuerpo(origen, destino, osrm, preferirGrafo: true));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await RuteoHost.Data(response);
        Assert.Equal(("grafo", "SinRuta"), (data.GetProperty("motor").GetString(), data.GetProperty("resultado").GetString()));
        Assert.Equal(JsonValueKind.Null, data.GetProperty("ruta").ValueKind);
    }

    // ---- User case (production, S32): OSRM enters coverage and later runs along a blocked segment ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_osrm_line_entering_coverage_and_later_running_along_a_block_gets_a_stitched_graph_detour(bool preferirGrafo)
    {
        // Mirrors the production trip: origin far south, outside the graph (FueraDeRed, origen); OSRM enters the network
        // from the south and runs north along column 3 over blocked segment 40 (column 3, rows 1→2) to a destination
        // inside the graph. The in-network part must be recomputed by the graph around 40.
        var bloqueado = Vertical(1, 3);
        await using var host = await RuteoHost.StartAsync("grilla", seed: r => r.Add(10, bloqueado, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1)));
        var origen = (-17.8000, LonColumna3);
        var destino = (-17.7801, -63.1765);   // on row 0, between columns 3 and 4
        var osrm = RuteoHost.Linea(origen, (-17.785, LonColumna3), (-17.783, LonColumna3), (-17.781, LonColumna3), (-17.780, LonColumna3), destino);

        var response = await host.Ruta(await host.Ciudadano(), Cuerpo(origen, destino, osrm, preferirGrafo ? true : null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await RuteoHost.Data(response);
        Assert.Equal(("grafo", "Ruta"), (data.GetProperty("motor").GetString(), data.GetProperty("resultado").GetString()));
        Assert.True(data.GetProperty("coberturaParcial").GetBoolean());
        Assert.True(data.GetProperty("sinCoberturaIncidentes").GetBoolean());
        Assert.Equal("origen", data.GetProperty("punto").GetString());
        var tramos = RuteoHost.Tramos(data);
        Assert.NotEmpty(tramos);
        Assert.DoesNotContain(bloqueado, tramos);
        var coords = Coordenadas(data);
        Assert.InRange(Math.Abs(coords[0].Lat - origen.Item1) + Math.Abs(coords[0].Lon - origen.Item2), 0, 1e-6);   // starts with the OSRM leg
        Assert.InRange(Math.Abs(coords[^1].Lat - -17.78) + Math.Abs(coords[^1].Lon - destino.Item2), 0, 1e-6);   // snapped destination on row 0
        // The answered line turns off column 3 at row 2 and never runs along 40 (its midpoint stays more than 30 m away).
        Assert.True(DistanciaM((-17.7815, LonColumna3), coords) > 30);
        Assert.Equal(("grafo", "Ruta"), (Assert.Single(host.Rutas.Filas).Motor, Assert.Single(host.Rutas.Filas).Resultado));
    }

    [Fact]
    public async Task An_osrm_line_entering_coverage_on_the_blocked_segment_itself_gets_a_stitched_graph_detour()
    {
        // Same trip, but the block is the very first network segment of the OSRM line (column 3, rows 4→5): the entry point
        // snaps onto the blocked segment and must move to a free one instead of giving up on the graph.
        var bloqueado = Vertical(4, 3);
        await using var host = await RuteoHost.StartAsync("grilla", seed: r => r.Add(10, bloqueado, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1)));
        var origen = (-17.8000, LonColumna3);
        var destino = (-17.7801, -63.1765);
        var osrm = RuteoHost.Linea(origen, (-17.785, LonColumna3), (-17.783, LonColumna3), (-17.781, LonColumna3), (-17.780, LonColumna3), destino);

        var data = await RuteoHost.Data(await host.Ruta(await host.Ciudadano(), Cuerpo(origen, destino, osrm, preferirGrafo: true)));

        Assert.Equal(("grafo", "Ruta"), (data.GetProperty("motor").GetString(), data.GetProperty("resultado").GetString()));
        Assert.True(data.GetProperty("coberturaParcial").GetBoolean());
        Assert.DoesNotContain(bloqueado, RuteoHost.Tramos(data));
        // The OSRM leg reaches node 34 (the end of 58) from the south, off the network; the line never runs along 58:
        // every answered position is at least 30 m from its midpoint.
        Assert.True(DistanciaM((-17.7845, LonColumna3), Coordenadas(data)) > 30);
    }

    /// <summary>Distance in metres from <paramref name="punto"/> to the closest piece of the answered line.</summary>
    private static double DistanciaM((double Lat, double Lon) punto, (double Lon, double Lat)[] linea)
    {
        var p = Utm20S.Proyectar(punto.Lat, punto.Lon);
        var minimo = double.MaxValue;
        for (var i = 1; i < linea.Length; i++)
        {
            var a = Utm20S.Proyectar(linea[i - 1].Lat, linea[i - 1].Lon);
            var b = Utm20S.Proyectar(linea[i].Lat, linea[i].Lon);
            double dx = b.X - a.X, dy = b.Y - a.Y;
            var largo2 = dx * dx + dy * dy;
            var t = largo2 <= 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / largo2, 0, 1);
            double x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
            minimo = Math.Min(minimo, Math.Sqrt(x * x + y * y));
        }
        return minimo;
    }

    // ---- Downloads for every signed-in Alerta account (C8) ----

    [Theory]
    [InlineData("/api/grafo/vigente")]
    [InlineData("/api/grafo/vigente/archivo")]
    [InlineData("/api/restricciones/vigentes")]
    public async Task Graph_and_restriction_downloads_are_open_to_any_signed_in_alerta_account(string path)
    {
        await using var host = await RuteoHost.StartAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Get, path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, path, await host.Ciudadano())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, path, await host.ConRoles(RolesAlerta.Ciudadano, RolesAlerta.Validador))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, path, await host.ConRoles(RolesAlerta.Cuadrilla))).StatusCode);
    }

    [Fact]
    public async Task A_water_module_session_cannot_download_the_graph_or_the_restrictions()
    {
        await using var host = await RuteoHost.StartAsync();
        host.Host.Local.Add(7, "operador", "clave-local", "Cortador");
        var login = await host.Host.Client.PostAsJsonAsync("/api/auth/login", new { login = "operador", password = "clave-local", rememberMe = false });
        var agua = (await RuteoHost.Data(login)).GetProperty("accessToken").GetString();
        foreach (var path in new[] { "/api/grafo/vigente", "/api/grafo/vigente/archivo", "/api/restricciones/vigentes" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Get, path, agua)).StatusCode);
    }

    [Fact]
    public async Task Only_the_graph_file_download_is_rate_limited_so_the_Sala_can_keep_reloading_restrictions()
    {
        await using var host = await RuteoHost.StartAsync(settings: new Dictionary<string, string?> { ["RateLimits:PorCuenta:PermitLimit"] = "1" });
        var token = await host.Ciudadano();
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, "/api/grafo/vigente/archivo", token)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await host.Host.Send(HttpMethod.Get, "/api/grafo/vigente/archivo", token)).StatusCode);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, "/api/grafo/vigente", token)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, "/api/restricciones/vigentes", token)).StatusCode);
        }
        var otra = await host.ConRoles(RolesAlerta.Ciudadano);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, "/api/grafo/vigente/archivo", otra)).StatusCode);
    }

    [Fact]
    public async Task Active_restrictions_for_a_citizen_carry_no_personal_data()
    {
        await using var host = await RuteoHost.StartAsync(seed: r =>
            r.Add(10, 60, RestrictionKind.Bloqueo, Ahora.AddHours(-1), Ahora.AddHours(1), incidente: Guid.NewGuid()));
        var token = await host.Ciudadano();

        var data = await RuteoHost.Data(await host.Host.Send(HttpMethod.Get, "/api/restricciones/vigentes", token));
        Assert.Equal(["idArchivoGrafo", "idInstantanea", "sha256", "desde", "generadoEn", "restricciones"], data.EnumerateObject().Select(p => p.Name).ToArray());
        var item = Assert.Single(data.GetProperty("restricciones").EnumerateArray());
        Assert.Equal(["idTramo", "tipo", "factor", "desde", "hasta"], item.EnumerateObject().Select(p => p.Name).ToArray());

        var conGeometria = await RuteoHost.Data(await host.Host.Send(HttpMethod.Get, "/api/restricciones/vigentes?geometria=1", token));
        var itemGeo = Assert.Single(conGeometria.GetProperty("restricciones").EnumerateArray());
        Assert.Equal(["idTramo", "tipo", "factor", "desde", "hasta", "geometria"], itemGeo.EnumerateObject().Select(p => p.Name).ToArray());
    }
}
