using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Crew GPS (contract C7, decision D1, plan Sala fase 5): <c>POST /api/cuadrillas/posicion</c> (only the Cuadrilla role, the
/// account comes from the token), <c>GET /api/cuadrillas/en-turno</c> (Validador, Administrador), the hub events to the
/// reviewers only, the 5 s throttle, the 120 s SinConexion boundary, the end of shift and the retention purge.
/// </summary>
public sealed class CuadrillaPosicionTests
{
    private const string Posicion = "/api/cuadrillas/posicion";
    private const string EnTurno = "/api/cuadrillas/en-turno";
    private static readonly TimeSpan Bolivia = TimeSpan.FromHours(-4);

    private static string Iso(DateTimeOffset fecha) => fecha.ToOffset(Bolivia).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture);

    private static Dictionary<string, object?> Punto(CuadrillasHost host, double lat = -17.7801, double lon = -63.179, string? turno = "activo", int? cola = 0, string? fecha = null) => new()
    {
        ["lat"] = lat, ["lon"] = lon, ["precisionM"] = 8.5, ["rumboGrados"] = 90.0, ["velocidadMs"] = 4.2,
        ["fechaDispositivo"] = fecha ?? Iso(host.Reloj.Now), ["ejecucionesEnCola"] = cola, ["turno"] = turno
    };

    private static Task<HttpResponseMessage> Enviar(CuadrillasHost host, string? token, object body) => host.Host.Send(HttpMethod.Post, Posicion, token, body);

    private static async Task Enviado(CuadrillasHost host, string token, object body)
    {
        var response = await Enviar(host, token, body);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<JsonElement[]> Lista(CuadrillasHost host, string? token = null)
    {
        var response = await host.Host.Send(HttpMethod.Get, EnTurno, token ?? await host.Validador());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await CuadrillasHost.Data(response)).GetProperty("items").EnumerateArray().ToArray();
    }

    private static string Estado(JsonElement item) => item.GetProperty("estado").GetString()!;

    // ---- Authorization by role ----

    [Fact]
    public async Task Only_a_crew_posts_a_position_and_it_is_stored_for_the_account_of_the_token_never_one_in_the_body()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (ciudadano, _) = await host.Incidentes.Ciudadano();
        var (validador, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var (cuadrilla, idCuadrilla) = await host.Cuadrilla();
        var (_, otraCuadrilla) = await host.Cuadrilla();

        Assert.Equal(HttpStatusCode.Unauthorized, (await Enviar(host, null, Punto(host))).StatusCode);
        foreach (var token in new[] { ciudadano, validador, admin })
            Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(host, token, Punto(host))).StatusCode);
        Assert.Empty(host.Posiciones.Snapshot());

        var body = Punto(host, cola: 3);
        body["idCuenta"] = otraCuadrilla;
        await Enviado(host, cuadrilla, body);

        var guardada = Assert.Single(host.Posiciones.Snapshot());
        Assert.Equal(new PosicionCuadrilla(idCuadrilla, -17.7801, -63.179, 8.5, 90, 4.2, host.Reloj.Now, host.Reloj.Now, 3, TurnosCuadrilla.Activo), guardada);
        Assert.Equal(Bolivia, guardada.FechaDispositivo.Offset);
    }

    [Fact]
    public async Task Only_validators_and_administrators_read_the_crews_on_shift()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (ciudadano, _) = await host.Incidentes.Ciudadano();
        var (cuadrilla, _) = await host.Cuadrilla();
        await Enviado(host, cuadrilla, Punto(host));

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Host.Send(HttpMethod.Get, EnTurno)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Get, EnTurno, ciudadano)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Get, EnTurno, cuadrilla)).StatusCode);
        foreach (var rol in new[] { RolesAlerta.Validador, RolesAlerta.Administrador })
            Assert.Single(await Lista(host, (await host.Incidentes.ConRoles(rol)).Token));
    }

    // ---- Validation ----

    public static TheoryData<string, object?, string> Invalidos() => new()
    {
        { "lat", 90.0001, "Indicá lat (entre -90 y 90) y lon (entre -180 y 180)." },
        { "lat", -90.0001, "Indicá lat (entre -90 y 90) y lon (entre -180 y 180)." },
        { "lon", 180.0001, "Indicá lat (entre -90 y 90) y lon (entre -180 y 180)." },
        { "lon", -180.0001, "Indicá lat (entre -90 y 90) y lon (entre -180 y 180)." },
        { "lat", null, "Indicá lat (entre -90 y 90) y lon (entre -180 y 180)." },
        { "lon", null, "Indicá lat (entre -90 y 90) y lon (entre -180 y 180)." },
        { "precisionM", -1.0, "precisionM y velocidadMs, si van, son números desde 0; rumboGrados, de 0 a menos de 360." },
        { "velocidadMs", -0.1, "precisionM y velocidadMs, si van, son números desde 0; rumboGrados, de 0 a menos de 360." },
        { "rumboGrados", 360.0, "precisionM y velocidadMs, si van, son números desde 0; rumboGrados, de 0 a menos de 360." },
        { "rumboGrados", -1.0, "precisionM y velocidadMs, si van, son números desde 0; rumboGrados, de 0 a menos de 360." },
        { "fechaDispositivo", null, "Indicá fechaDispositivo en formato ISO 8601 con zona horaria (por ejemplo 2026-12-09T10:15:00-04:00)." },
        { "fechaDispositivo", "2026-12-10T08:00:00", "Indicá fechaDispositivo en formato ISO 8601 con zona horaria (por ejemplo 2026-12-09T10:15:00-04:00)." },
        { "fechaDispositivo", "ayer", "Indicá fechaDispositivo en formato ISO 8601 con zona horaria (por ejemplo 2026-12-09T10:15:00-04:00)." },
        { "ejecucionesEnCola", null, "Indicá ejecucionesEnCola: un entero desde 0." },
        { "ejecucionesEnCola", -1, "Indicá ejecucionesEnCola: un entero desde 0." },
        { "turno", null, "Indicá turno: activo o fin." },
        { "turno", "pausa", "Indicá turno: activo o fin." }
    };

    [Theory]
    [MemberData(nameof(Invalidos))]
    public async Task An_invalid_field_answers_400_and_stores_nothing(string campo, object? valor, string detalle)
    {
        await using var host = await CuadrillasHost.StartAsync(grafo: null);
        var (cuadrilla, _) = await host.Cuadrilla();
        var body = Punto(host);
        body[campo] = valor;

        var response = await Enviar(host, cuadrilla, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(detalle, await AlertaHost.Detail(response));
        Assert.Empty(host.Posiciones.Snapshot());
    }

    [Fact]
    public async Task A_device_time_more_than_5_minutes_ahead_is_rejected_and_exactly_5_minutes_is_accepted()
    {
        await using var host = await CuadrillasHost.StartAsync(grafo: null);
        var (cuadrilla, _) = await host.Cuadrilla();

        var adelantada = await Enviar(host, cuadrilla, Punto(host, fecha: Iso(host.Reloj.Now.AddMinutes(5).AddMilliseconds(1))));
        Assert.Equal(HttpStatusCode.BadRequest, adelantada.StatusCode);
        Assert.Equal("fechaDispositivo está más de 5 minutos adelantada respecto del servidor: revisá la hora del teléfono.", await AlertaHost.Detail(adelantada));
        Assert.Empty(host.Posiciones.Snapshot());

        await Enviado(host, cuadrilla, Punto(host, fecha: Iso(host.Reloj.Now.AddMinutes(5))));
        Assert.Single(host.Posiciones.Snapshot());
    }

    [Fact]
    public async Task Optional_fields_may_be_omitted_and_the_extreme_coordinates_are_valid()
    {
        await using var host = await CuadrillasHost.StartAsync(grafo: null);
        var (cuadrilla, id) = await host.Cuadrilla();

        await Enviado(host, cuadrilla, new { lat = 90.0, lon = -180.0, fechaDispositivo = Iso(host.Reloj.Now), ejecucionesEnCola = 0, turno = "activo" });

        Assert.Equal(new PosicionCuadrilla(id, 90, -180, null, null, null, host.Reloj.Now, host.Reloj.Now, 0, TurnosCuadrilla.Activo), Assert.Single(host.Posiciones.Snapshot()));
    }

    // ---- Throttle ----

    [Fact]
    public async Task At_most_one_point_is_stored_per_account_every_5_seconds_and_the_extra_ones_answer_204()
    {
        await using var host = await CuadrillasHost.StartAsync(grafo: null);
        var (ana, idAna) = await host.Cuadrilla();
        var (beto, idBeto) = await host.Cuadrilla();
        var inicio = host.Reloj.Now;

        await Enviado(host, ana, Punto(host, cola: 1));
        await Enviado(host, beto, Punto(host));                               // another account is not throttled
        host.Reloj.Now = inicio.AddMilliseconds(4999);
        await Enviado(host, ana, Punto(host, cola: 2));                       // ignored
        Assert.Equal([(idAna, 1), (idBeto, 0)], host.Posiciones.Snapshot().Select(p => (p.IdCuenta, p.EjecucionesEnCola)));

        host.Reloj.Now = inicio.AddSeconds(5);
        await Enviado(host, ana, Punto(host, cola: 3));
        Assert.Equal([(idAna, 1), (idBeto, 0), (idAna, 3)], host.Posiciones.Snapshot().Select(p => (p.IdCuenta, p.EjecucionesEnCola)));
    }

    [Fact]
    public async Task The_end_of_shift_is_stored_even_within_the_5_seconds()
    {
        await using var host = await CuadrillasHost.StartAsync(grafo: null);
        var (ana, _) = await host.Cuadrilla();

        await Enviado(host, ana, Punto(host));
        host.Reloj.Now = host.Reloj.Now.AddSeconds(1);
        await Enviado(host, ana, Punto(host, turno: "fin"));

        Assert.Equal([TurnosCuadrilla.Activo, TurnosCuadrilla.Fin], host.Posiciones.Snapshot().Select(p => p.Turno));
        Assert.Empty(await Lista(host));
    }

    // ---- States ----

    [Fact]
    public async Task The_list_has_the_contract_fields_and_a_crew_without_open_orders_is_EnTurno_until_120_seconds()
    {
        await using var host = await CuadrillasHost.StartAsync(grafo: null);
        var cuenta = host.Host.Store.Add("Cuadrilla Norte", "norte@example.com", roles: [RolesAlerta.Cuadrilla]);
        var token = await host.Host.SignInAs(cuenta);
        var enviada = host.Reloj.Now;
        await Enviado(host, token, Punto(host, lat: -17.78, lon: -63.18, cola: 2));

        host.Reloj.Now = enviada.AddSeconds(120);
        var item = Assert.Single(await Lista(host));
        Assert.Equal(["idCuenta", "nombre", "lat", "lon", "ultimaPosicionEn", "ejecucionesEnCola", "estado", "ordenesAbiertas", "idOrdenEnCurso", "codigo"],
            item.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal((cuenta.Id, "Cuadrilla Norte", -17.78, -63.18, 2, "EnTurno", 0),
            (item.GetProperty("idCuenta").GetGuid(), item.GetProperty("nombre").GetString(), item.GetProperty("lat").GetDouble(), item.GetProperty("lon").GetDouble(),
             item.GetProperty("ejecucionesEnCola").GetInt32(), Estado(item), item.GetProperty("ordenesAbiertas").GetInt32()));
        Assert.Equal(enviada, item.GetProperty("ultimaPosicionEn").GetDateTimeOffset());
        Assert.Matches(@"[+-]\d\d:\d\d$|Z$", item.GetProperty("ultimaPosicionEn").GetString()!);
        Assert.Equal(JsonValueKind.Null, item.GetProperty("idOrdenEnCurso").ValueKind);
        Assert.Equal(JsonValueKind.Null, item.GetProperty("codigo").ValueKind);

        host.Reloj.Now = enviada.AddSeconds(120).AddMilliseconds(1);
        Assert.Equal("SinConexion", Estado(Assert.Single(await Lista(host))));
    }

    [Fact]
    public async Task A_crew_with_an_open_order_is_EnRuta_while_connected_and_SinConexion_after_120_seconds()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (cuadrilla, id) = await host.Cuadrilla();
        var primera = await host.CrearOk(await host.IncidenteValidado(), id);
        host.Reloj.Now = host.Reloj.Now.AddMinutes(1);
        var segunda = await host.CrearOk(await host.IncidenteValidado(), id);
        var enviada = host.Reloj.Now;
        await Enviado(host, cuadrilla, Punto(host));

        var item = Assert.Single(await Lista(host));
        // The order in progress is the first of «mis órdenes» (newest assignment first).
        Assert.Equal(("EnRuta", 2, segunda), (Estado(item), item.GetProperty("ordenesAbiertas").GetInt32(), item.GetProperty("idOrdenEnCurso").GetGuid()));
        Assert.NotEqual(primera, segunda);

        host.Reloj.Now = enviada.AddSeconds(121);
        Assert.Equal("SinConexion", Estado(Assert.Single(await Lista(host))));
    }

    [Fact]
    public async Task A_crew_is_listed_while_its_last_point_is_at_most_12_hours_old()
    {
        await using var host = await CuadrillasHost.StartAsync(grafo: null);
        var (cuadrilla, _) = await host.Cuadrilla();
        var enviada = host.Reloj.Now;
        await Enviado(host, cuadrilla, Punto(host));

        host.Reloj.Now = enviada.AddHours(12);
        Assert.Equal("SinConexion", Estado(Assert.Single(await Lista(host))));
        host.Reloj.Now = enviada.AddHours(12).AddMilliseconds(1);
        Assert.Empty(await Lista(host));
    }

    [Fact]
    public async Task After_the_end_of_shift_the_crew_is_not_listed_until_it_starts_a_new_shift()
    {
        await using var host = await CuadrillasHost.StartAsync(grafo: null);
        var (ana, idAna) = await host.Cuadrilla();
        var (beto, idBeto) = await host.Cuadrilla();
        await Enviado(host, ana, Punto(host));
        await Enviado(host, beto, Punto(host));
        Assert.Equal(2, (await Lista(host)).Length);

        host.Reloj.Now = host.Reloj.Now.AddSeconds(30);
        await Enviado(host, ana, Punto(host, turno: "fin"));
        Assert.Equal([idBeto], (await Lista(host)).Select(i => i.GetProperty("idCuenta").GetGuid()));

        host.Reloj.Now = host.Reloj.Now.AddHours(1);
        await Enviado(host, ana, Punto(host));
        Assert.Contains(idAna, (await Lista(host)).Select(i => i.GetProperty("idCuenta").GetGuid()));
    }

    [Fact]
    public async Task A_crew_that_lost_the_role_or_was_suspended_is_not_listed()
    {
        await using var host = await CuadrillasHost.StartAsync(grafo: null);
        var cuenta = host.Host.Store.Add("Cuadrilla Sur", "sur@example.com", roles: [RolesAlerta.Cuadrilla]);
        await Enviado(host, await host.Host.SignInAs(cuenta), Punto(host));
        Assert.Single(await Lista(host));

        host.Host.Store.Cuentas[cuenta.Id] = cuenta with { Estado = EstadosCuenta.Suspendida };
        Assert.Empty(await Lista(host));
    }

    // ---- Hub ----

    [Fact]
    public async Task The_position_event_reaches_validators_and_administrators_once_and_never_crews()
    {
        await using var host = await CuadrillasHost.StartAsync(grafo: null);
        var (validadorToken, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (adminToken, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var (dobleToken, _) = await host.Incidentes.ConRoles(RolesAlerta.Validador, RolesAlerta.Administrador);
        var (cuadrillaToken, idCuadrilla) = await host.Cuadrilla();
        var (otraToken, _) = await host.Cuadrilla();
        await using var validador = await host.Hub(validadorToken);
        await using var admin = await host.Hub(adminToken);
        await using var doble = await host.Hub(dobleToken);
        await using var propia = await host.Hub(cuadrillaToken);
        await using var otra = await host.Hub(otraToken);

        await Enviado(host, cuadrillaToken, Punto(host, cola: 4));

        var evento = await validador.EsperarAsync(EventosPosicionCuadrilla.PosicionCuadrillaActualizada);
        var lista = Assert.Single(await Lista(host));
        Assert.Equal(lista.GetRawText(), evento.GetRawText());
        Assert.Equal((idCuadrilla, 4, "EnTurno"), (evento.GetProperty("idCuenta").GetGuid(), evento.GetProperty("ejecucionesEnCola").GetInt32(), Estado(evento)));
        await admin.EsperarAsync(EventosPosicionCuadrilla.PosicionCuadrillaActualizada);
        await doble.EsperarAsync(EventosPosicionCuadrilla.PosicionCuadrillaActualizada);

        // A throttled point is not published; the end of shift sends TurnoCuadrillaTerminado { idCuenta }.
        host.Reloj.Now = host.Reloj.Now.AddSeconds(1);
        await Enviado(host, cuadrillaToken, Punto(host));
        await Enviado(host, cuadrillaToken, Punto(host, turno: "fin"));
        var fin = await validador.EsperarAsync(EventosPosicionCuadrilla.TurnoCuadrillaTerminado);
        Assert.Equal(["idCuenta"], fin.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(idCuadrilla, fin.GetProperty("idCuenta").GetGuid());
        await admin.EsperarAsync(EventosPosicionCuadrilla.TurnoCuadrillaTerminado);
        await doble.EsperarAsync(EventosPosicionCuadrilla.TurnoCuadrillaTerminado);

        await Task.Delay(300);
        foreach (var cliente in new[] { validador, admin, doble })
        {
            Assert.Single(cliente.Mensajes, m => m.Target == EventosPosicionCuadrilla.PosicionCuadrillaActualizada);
            Assert.Single(cliente.Mensajes, m => m.Target == EventosPosicionCuadrilla.TurnoCuadrillaTerminado);
        }
        foreach (var cuadrilla in new[] { propia, otra })
            Assert.DoesNotContain(cuadrilla.Mensajes, m => m.Target is EventosPosicionCuadrilla.PosicionCuadrillaActualizada or EventosPosicionCuadrilla.TurnoCuadrillaTerminado);
    }

    // ---- Retention and account deletion ----

    [Fact]
    public async Task The_purge_deletes_points_older_than_the_configured_retention_and_keeps_the_cutoff()
    {
        await using var host = await CuadrillasHost.StartAsync(grafo: null, settings: new Dictionary<string, string?> { ["Cuadrillas:RetencionPosicionesHoras"] = "6" });
        var ahora = host.Reloj.Now;
        var cuenta = Guid.NewGuid();
        PosicionCuadrilla En(DateTimeOffset fecha) => new(cuenta, -17.78, -63.18, null, null, null, fecha, fecha, 0, TurnosCuadrilla.Activo);
        host.Posiciones.Agregar(En(ahora.AddHours(-6).AddMilliseconds(-1)));
        host.Posiciones.Agregar(En(ahora.AddHours(-6)));
        host.Posiciones.Agregar(En(ahora.AddMinutes(-1)));

        var borradas = await host.Host.App.Services.GetRequiredService<PosicionCuadrillaService>().PurgarAsync();

        Assert.Equal(1, borradas);
        Assert.Equal([ahora.AddHours(-6), ahora.AddMinutes(-1)], host.Posiciones.Snapshot().Select(p => p.FechaRecepcion));
        Assert.Contains(host.Host.App.Services.GetServices<IHostedService>(), s => s is PosicionesCuadrillaPurgaHostedService);
    }

    [Theory]
    [InlineData(null, 24)]
    [InlineData("", 24)]
    [InlineData("0", 24)]
    [InlineData("721", 24)]
    [InlineData("1.5", 24)]
    [InlineData("abc", 24)]
    [InlineData("1", 1)]
    [InlineData("720", 720)]
    public void The_retention_defaults_to_24_hours(string? valor, int horas)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Cuadrillas:RetencionPosicionesHoras"] = valor }).Build();
        Assert.Equal(horas, PosicionCuadrillaOptions.From(configuration).RetencionHoras);
    }

    [Fact]
    public async Task Deleting_the_crew_account_deletes_its_positions()
    {
        await using var host = await CuadrillasHost.StartAsync(grafo: null);
        var (ana, idAna) = await host.Cuadrilla();
        var (beto, idBeto) = await host.Cuadrilla();
        await Enviado(host, ana, Punto(host));
        await Enviado(host, beto, Punto(host));

        Assert.Equal(HttpStatusCode.NoContent, (await host.Host.Send(HttpMethod.Delete, "/api/cuentas/yo", ana)).StatusCode);

        Assert.Equal([idBeto], host.Posiciones.Snapshot().Select(p => p.IdCuenta));
        Assert.DoesNotContain(idAna, (await Lista(host)).Select(i => i.GetProperty("idCuenta").GetGuid()));
    }
}
