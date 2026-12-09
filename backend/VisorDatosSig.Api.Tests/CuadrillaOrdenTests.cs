using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Crew orders (plan Etapa 7, §7.4, §8; T22): creation from a validated drainage incident, the team list, the crew's own
/// orders, cancellation, reassignment, real-time events and the push to the assigned crew.
/// </summary>
public sealed class CuadrillaOrdenTests
{
    private const string NoGenera = "Solo los incidentes de tipo Sumidero tapado o Canal desbordado generan órdenes de cuadrilla.";
    private const string NoCuadrilla = "La cuenta elegida no es una cuadrilla activa.";
    private const string Preventiva = "Las órdenes preventivas se crean con la alerta de lluvia, que todavía no está disponible. Creá una orden correctiva desde un incidente validado.";

    [Theory]
    [InlineData(CuadrillasHost.SumideroTapado)]
    [InlineData(CuadrillasHost.CanalDesbordado)]
    public async Task A_validator_creates_a_corrective_order_from_a_validated_drainage_incident(int idTipo)
    {
        await using var host = await CuadrillasHost.StartAsync();
        var incidente = await host.IncidenteValidado(idTipo);
        var (_, idCuadrilla) = await host.Cuadrilla();

        var response = await host.Crear(await host.Validador(), incidente, idCuadrilla, prioridad: "alta", indicaciones: "  Llevar la sonda  ");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var data = await CuadrillasHost.Data(response);
        var id = data.GetProperty("id").GetGuid();
        Assert.Equal($"/api/cuadrillas/ordenes/{id}", response.Headers.Location?.OriginalString);
        Assert.Equal(("Correctiva", "Asignada", "Alta", "Llevar la sonda"),
            (data.GetProperty("tipo").GetString(), data.GetProperty("estado").GetString(), data.GetProperty("prioridad").GetString(), data.GetProperty("indicaciones").GetString()));
        Assert.Equal(idCuadrilla, data.GetProperty("cuadrilla").GetProperty("id").GetGuid());
        Assert.Equal(incidente, data.GetProperty("incidente").GetProperty("id").GetGuid());
        var guardada = host.Datos.Orden(id)!;
        Assert.Equal((incidente, idCuadrilla, TiposOrden.Correctiva, EstadosOrden.Asignada, PrioridadesOrden.Alta, host.Reloj.Now, (DateTimeOffset?)null),
            (guardada.IdIncidente!.Value, guardada.IdCuenta!.Value, guardada.Tipo, guardada.Estado, guardada.Prioridad, guardada.FechaAsignacion, guardada.FechaCierre));
        // The incident itself does not change.
        Assert.Equal(EstadosIncidente.Validado, host.Incidentes.Incidentes.Get(incidente)!.Estado);
    }

    [Theory]
    [InlineData(CuadrillasHost.CalleAnegada)]
    [InlineData(CuadrillasHost.FugaAgua)]
    [InlineData(CuadrillasHost.Bache)]
    public async Task Other_incident_types_do_not_generate_orders(int idTipo)
    {
        await using var host = await CuadrillasHost.StartAsync();
        var incidente = await host.IncidenteValidado(idTipo);
        var (_, idCuadrilla) = await host.Cuadrilla();

        var response = await host.Crear(await host.Validador(), incidente, idCuadrilla);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(NoGenera, await AlertaHost.Detail(response));
        Assert.Empty(host.Datos.Ordenes);
    }

    [Fact]
    public async Task Only_a_validated_incident_generates_an_order()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var pendiente = await host.IncidenteValidado(validar: false);
        var derivado = await host.IncidenteValidado();
        var resuelto = await host.IncidenteValidado();
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var entidad = (await CuadrillasHost.Data(await host.Host.Send(HttpMethod.Post, "/api/admin/entidades", admin, new { nombre = "Entidad de prueba" }))).GetProperty("idEntidad").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(await host.Validador(), derivado, "derivar", new { idEntidad = entidad })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(await host.Validador(), resuelto, "resolver")).StatusCode);
        var (_, idCuadrilla) = await host.Cuadrilla();

        foreach (var (id, estado) in new[] { (pendiente, "Pendiente"), (derivado, "Derivado"), (resuelto, "Resuelto") })
        {
            var response = await host.Crear(await host.Validador(), id, idCuadrilla);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal($"Solo un incidente Validado genera una orden de cuadrilla; este está en estado {estado}.", await AlertaHost.Detail(response));
        }
        Assert.Empty(host.Datos.Ordenes);
    }

    [Fact]
    public async Task The_order_must_go_to_an_active_crew_account()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var incidente = await host.IncidenteValidado();
        var (_, idValidador) = await host.Incidentes.ConRoles(RolesAlerta.Validador);
        var (_, idCiudadano) = await host.Incidentes.Ciudadano();
        var (cuadrilla, idEliminada) = await host.Cuadrilla();
        Assert.Equal(HttpStatusCode.NoContent, (await host.Host.Send(HttpMethod.Delete, "/api/cuentas/yo", cuadrilla)).StatusCode);

        foreach (var cuenta in new[] { idValidador, idCiudadano, idEliminada, Guid.NewGuid() })
        {
            var response = await host.Crear(await host.Validador(), incidente, cuenta);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Equal(NoCuadrilla, await AlertaHost.Detail(response));
        }
        Assert.Empty(host.Datos.Ordenes);
    }

    [Theory]
    [InlineData(null, "Alta", null, 400, "Indicá la cuenta de la cuadrilla (idCuenta).")]
    [InlineData("cuadrilla", null, null, 400, "Indicá la prioridad: Alta, Media o Baja.")]
    [InlineData("cuadrilla", "Urgente", null, 400, "Indicá la prioridad: Alta, Media o Baja.")]
    [InlineData("cuadrilla", "Alta", "Mensual", 400, "Tipo de orden no válido: Correctiva o Preventiva.")]
    [InlineData("cuadrilla", "Alta", "Preventiva", 422, Preventiva)]
    public async Task Invalid_orders_are_rejected_and_nothing_is_stored(string? cuenta, string? prioridad, string? tipo, int status, string detalle)
    {
        await using var host = await CuadrillasHost.StartAsync();
        var incidente = await host.IncidenteValidado();
        var (_, idCuadrilla) = await host.Cuadrilla();

        var response = await host.Crear(await host.Validador(), incidente, cuenta is null ? null : idCuadrilla, prioridad, tipo);

        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        Assert.Equal(detalle, await AlertaHost.Detail(response));
        Assert.Empty(host.Datos.Ordenes);
    }

    [Fact]
    public async Task Missing_or_unknown_incidents_and_long_instructions_are_rejected()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (_, idCuadrilla) = await host.Cuadrilla();
        var incidente = await host.IncidenteValidado();

        var sinIncidente = await host.Crear(await host.Validador(), null, idCuadrilla);
        var inexistente = await host.Crear(await host.Validador(), Guid.NewGuid(), idCuadrilla);
        var larga = await host.Crear(await host.Validador(), incidente, idCuadrilla, indicaciones: new string('x', 501));

        Assert.Equal((HttpStatusCode.BadRequest, "Indicá el incidente (idIncidente)."), (sinIncidente.StatusCode, await AlertaHost.Detail(sinIncidente)));
        Assert.Equal((HttpStatusCode.NotFound, "El incidente no existe."), (inexistente.StatusCode, await AlertaHost.Detail(inexistente)));
        Assert.Equal((HttpStatusCode.BadRequest, "Las indicaciones pueden tener hasta 500 caracteres."), (larga.StatusCode, await AlertaHost.Detail(larga)));
        Assert.Empty(host.Datos.Ordenes);
    }

    [Fact]
    public async Task An_incident_has_at_most_one_open_order()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var incidente = await host.IncidenteValidado();
        var (_, uno) = await host.Cuadrilla();
        var (_, dos) = await host.Cuadrilla();
        var primera = await host.CrearOk(incidente, uno);

        var segunda = await host.Crear(await host.Validador(), incidente, dos);

        Assert.Equal(HttpStatusCode.Conflict, segunda.StatusCode);
        Assert.Equal("El incidente ya tiene una orden abierta. Reasignala o cancelala antes de crear otra.", await AlertaHost.Detail(segunda));
        Assert.Equal(primera, Assert.Single(host.Datos.Ordenes).Key);

        // After cancelling, a new order can be created.
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Post, $"/api/cuadrillas/ordenes/{primera}/cancelar", await host.Validador(), new { motivo = "Otra cuadrilla" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await host.Crear(await host.Validador(), incidente, dos)).StatusCode);
    }

    [Fact]
    public async Task Only_validators_and_administrators_create_and_list_orders()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var incidente = await host.IncidenteValidado();
        var (cuadrilla, idCuadrilla) = await host.Cuadrilla();
        var (ciudadano, _) = await host.Incidentes.Ciudadano();
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Crear(null, incidente, idCuadrilla)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Crear(cuadrilla, incidente, idCuadrilla)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Crear(ciudadano, incidente, idCuadrilla)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/ordenes", cuadrilla)).StatusCode);
        Assert.Empty(host.Datos.Ordenes);
        Assert.Equal(HttpStatusCode.Created, (await host.Crear(admin, incidente, idCuadrilla)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/ordenes", admin)).StatusCode);
    }

    [Fact]
    public async Task The_team_list_filters_by_state_account_and_dates_and_pages()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (_, uno) = await host.Cuadrilla();
        var (_, dos) = await host.Cuadrilla();
        var inicio = host.Reloj.Now;
        var a = await host.CrearOk(await host.IncidenteValidado(), uno);
        host.Reloj.Now = inicio.AddHours(1);
        var b = await host.CrearOk(await host.IncidenteValidado(), dos);
        host.Reloj.Now = inicio.AddHours(2);
        var c = await host.CrearOk(await host.IncidenteValidado(), uno);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Post, $"/api/cuadrillas/ordenes/{c}/cancelar", await host.Validador())).StatusCode);

        async Task<Guid[]> Ids(string query)
        {
            var response = await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/ordenes" + query, await host.Validador());
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await CuadrillasHost.Data(response)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToArray();
        }

        Assert.Equal([c, b, a], await Ids(""));
        Assert.Equal([b, a], await Ids("?estado=Asignada"));
        Assert.Equal([c], await Ids("?estado=cancelada"));
        Assert.Equal([c, a], await Ids($"?cuenta={uno}"));
        var desde = Uri.EscapeDataString(inicio.AddMinutes(30).ToString("O"));
        var hasta = Uri.EscapeDataString(inicio.AddMinutes(90).ToString("O"));
        Assert.Equal([b], await Ids($"?desde={desde}&hasta={hasta}"));
        var pagina = await CuadrillasHost.Data(await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/ordenes?page=2&pageSize=2", await host.Validador()));
        Assert.Equal((3, 2, 2), (pagina.GetProperty("total").GetInt32(), pagina.GetProperty("page").GetInt32(), pagina.GetProperty("pageSize").GetInt32()));
        Assert.Equal([a], pagina.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()));

        var invalido = await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/ordenes?estado=Perdida", await host.Validador());
        Assert.Equal((HttpStatusCode.BadRequest, "Estado no válido: Perdida. Estados: Asignada, Observada, Completada, Cancelada."), (invalido.StatusCode, await AlertaHost.Detail(invalido)));
        var fecha = await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/ordenes?desde=ayer", await host.Validador());
        Assert.Equal((HttpStatusCode.BadRequest, "desde y hasta van en formato ISO 8601 (por ejemplo 2026-12-09T00:00:00Z)."), (fecha.StatusCode, await AlertaHost.Detail(fecha)));
    }

    [Fact]
    public async Task A_crew_sees_only_its_own_open_orders_with_location_type_and_segments()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (ana, idAna) = await host.Cuadrilla();
        var (beto, idBeto) = await host.Cuadrilla();
        var incidente = await host.IncidenteValidado();
        var propia = await host.CrearOk(incidente, idAna);
        await host.CrearOk(await host.IncidenteValidado(CuadrillasHost.CanalDesbordado), idBeto);

        var response = await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/mis-ordenes", ana);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var item = Assert.Single((await CuadrillasHost.Data(response)).GetProperty("items").EnumerateArray());
        Assert.Equal(propia, item.GetProperty("id").GetGuid());
        var inc = item.GetProperty("incidente");
        Assert.Equal((incidente, "Sumidero tapado", CuadrillasHost.SumideroTapado, IncidentesHost.SobreTramo60.Lat, IncidentesHost.SobreTramo60.Lon),
            (inc.GetProperty("id").GetGuid(), inc.GetProperty("tipo").GetString(), inc.GetProperty("idTipo").GetInt32(), inc.GetProperty("lat").GetDouble(), inc.GetProperty("lon").GetDouble()));
        var afectados = item.GetProperty("tramosAfectados").EnumerateArray().Select(t => t.GetInt64()).ToArray();
        var activos = host.Incidentes.Restricciones.Filas.Where(r => r.IdIncidente == incidente && r.Activa).Select(r => r.IdTramo).Distinct().Order().ToArray();
        Assert.NotEmpty(activos);
        Assert.Equal(activos, afectados.Order());
        Assert.Contains(60L, item.GetProperty("tramosSugeridos").EnumerateArray().Select(t => t.GetInt64()));
        var geometria = item.GetProperty("tramosGeometria");
        Assert.Equal("FeatureCollection", geometria.GetProperty("type").GetString());
        Assert.Contains(geometria.GetProperty("features").EnumerateArray(), f => f.GetProperty("id").GetInt64() == 60 && f.GetProperty("geometry").GetProperty("type").GetString() == "LineString");
        Assert.False(item.TryGetProperty("cuadrilla", out _));

        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/mis-ordenes", await host.Validador())).StatusCode);
        var deBeto = await CuadrillasHost.Data(await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/mis-ordenes", beto));
        Assert.DoesNotContain(deBeto.GetProperty("items").EnumerateArray(), i => i.GetProperty("id").GetGuid() == propia);
    }

    [Fact]
    public async Task A_crew_cannot_read_another_crews_order_and_gets_404()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (ana, idAna) = await host.Cuadrilla();
        var (beto, _) = await host.Cuadrilla();
        var orden = await host.CrearOk(await host.IncidenteValidado(), idAna);

        var ajena = await host.Host.Send(HttpMethod.Get, $"/api/cuadrillas/ordenes/{orden}", beto);
        var inexistente = await host.Host.Send(HttpMethod.Get, $"/api/cuadrillas/ordenes/{Guid.NewGuid()}", beto);
        var propia = await host.Host.Send(HttpMethod.Get, $"/api/cuadrillas/ordenes/{orden}", ana);
        var equipo = await host.Host.Send(HttpMethod.Get, $"/api/cuadrillas/ordenes/{orden}", await host.Validador());

        Assert.Equal((HttpStatusCode.NotFound, "La orden no existe."), (ajena.StatusCode, await AlertaHost.Detail(ajena)));
        Assert.Equal((HttpStatusCode.NotFound, "La orden no existe."), (inexistente.StatusCode, await AlertaHost.Detail(inexistente)));
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (propia.StatusCode, equipo.StatusCode));
        Assert.Empty((await CuadrillasHost.Data(equipo)).GetProperty("ejecuciones").EnumerateArray());
    }

    [Fact]
    public async Task Cancelling_closes_an_open_order_and_tells_the_crew()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var logs = new CapturedLogs();
        host.Host.App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().AddProvider(logs);
        var (ana, idAna) = await host.Cuadrilla();
        var orden = await host.CrearOk(await host.IncidenteValidado(), idAna);
        var hub = await host.Hub(ana);
        await using var _ = hub!;

        var response = await host.Host.Send(HttpMethod.Post, $"/api/cuadrillas/ordenes/{orden}/cancelar", await host.Validador(), new { motivo = "Lo resolvió el municipio" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Cancelada", (await CuadrillasHost.Data(response)).GetProperty("estado").GetString());
        Assert.Equal((EstadosOrden.Cancelada, host.Reloj.Now), (host.Datos.Orden(orden)!.Estado, host.Datos.Orden(orden)!.FechaCierre!.Value));
        var evento = await hub!.EsperarAsync("OrdenCuadrillaRetirada");
        Assert.Equal((orden, "Cancelada"), (evento.GetProperty("idOrden").GetGuid(), evento.GetProperty("motivo").GetString()));
        Assert.Contains(logs.Messages, m => m.Contains("AlertaOrdenCuadrillaCancelada", StringComparison.Ordinal) && m.Contains(orden.ToString(), StringComparison.Ordinal));

        var otraVez = await host.Host.Send(HttpMethod.Post, $"/api/cuadrillas/ordenes/{orden}/cancelar", await host.Validador());
        Assert.Equal((HttpStatusCode.Conflict, "La orden ya está Cancelada."), (otraVez.StatusCode, await AlertaHost.Detail(otraVez)));
        var noExiste = await host.Host.Send(HttpMethod.Post, $"/api/cuadrillas/ordenes/{Guid.NewGuid()}/cancelar", await host.Validador());
        Assert.Equal((HttpStatusCode.NotFound, "La orden no existe."), (noExiste.StatusCode, await AlertaHost.Detail(noExiste)));
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Post, $"/api/cuadrillas/ordenes/{orden}/cancelar", ana)).StatusCode);
    }

    [Fact]
    public async Task Reassigning_moves_an_open_order_to_another_active_crew()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (ana, idAna) = await host.Cuadrilla();
        var (beto, idBeto) = await host.Cuadrilla();
        var (_, idCiudadano) = await host.Incidentes.Ciudadano();
        var orden = await host.CrearOk(await host.IncidenteValidado(), idAna);
        var hubAna = await host.Hub(ana);
        var hubBeto = await host.Hub(beto);
        await using var a = hubAna!;
        await using var b = hubBeto!;
        host.Reloj.Now = host.Reloj.Now.AddMinutes(5);

        var noCuadrilla = await host.Host.Send(HttpMethod.Post, $"/api/cuadrillas/ordenes/{orden}/reasignar", await host.Validador(), new { idCuenta = idCiudadano });
        var misma = await host.Host.Send(HttpMethod.Post, $"/api/cuadrillas/ordenes/{orden}/reasignar", await host.Validador(), new { idCuenta = idAna });
        var response = await host.Host.Send(HttpMethod.Post, $"/api/cuadrillas/ordenes/{orden}/reasignar", await host.Validador(), new { idCuenta = idBeto });

        Assert.Equal((HttpStatusCode.UnprocessableEntity, NoCuadrilla), (noCuadrilla.StatusCode, await AlertaHost.Detail(noCuadrilla)));
        Assert.Equal((HttpStatusCode.BadRequest, "La orden ya está asignada a esa cuenta."), (misma.StatusCode, await AlertaHost.Detail(misma)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var guardada = host.Datos.Orden(orden)!;
        Assert.Equal((idBeto, EstadosOrden.Asignada, host.Reloj.Now), (guardada.IdCuenta!.Value, guardada.Estado, guardada.FechaAsignacion));
        Assert.Equal(orden, (await hubAna!.EsperarAsync("OrdenCuadrillaRetirada", e => e.GetProperty("motivo").GetString() == "Reasignada")).GetProperty("idOrden").GetGuid());
        Assert.Equal(orden, (await hubBeto!.EsperarAsync("OrdenCuadrillaAsignada")).GetProperty("id").GetGuid());
        Assert.Empty((await CuadrillasHost.Data(await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/mis-ordenes", ana))).GetProperty("items").EnumerateArray());
        Assert.Single((await CuadrillasHost.Data(await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/mis-ordenes", beto))).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task A_new_order_reaches_only_the_assigned_crew_in_real_time_and_by_push()
    {
        await using var host = await CuadrillasHost.StartAsync();
        var (ana, idAna) = await host.Cuadrilla();
        var (beto, _) = await host.Cuadrilla();
        await host.Notificaciones.RegistrarDispositivoOk(ana, "token-ana");
        await host.Notificaciones.RegistrarDispositivoOk(beto, "token-beto");
        var incidente = await host.IncidenteValidado();
        var hubAna = await host.Hub(ana);
        var hubBeto = await host.Hub(beto);
        var hubValidador = await host.Hub(await host.Validador());
        await using var a = hubAna!;
        await using var b = hubBeto!;
        await using var v = hubValidador!;
        var procesados = host.Notificaciones.Cola.Procesados;

        var orden = await host.CrearOk(incidente, idAna);

        var evento = await hubAna!.EsperarAsync("OrdenCuadrillaAsignada");
        Assert.Equal((orden, incidente), (evento.GetProperty("id").GetGuid(), evento.GetProperty("incidente").GetProperty("id").GetGuid()));
        Assert.Equal(orden, (await hubValidador!.EsperarAsync("OrdenCuadrillaActualizada")).GetProperty("id").GetGuid());
        await host.Notificaciones.EsperarProcesados(procesados + 1);
        var envio = Assert.Single(host.Notificaciones.Sender.Envios, e => e.Mensaje.Datos["tipo"] == "OrdenAsignada");
        Assert.Equal(["token-ana"], envio.Tokens);
        Assert.Equal(("Nueva orden de cuadrilla", orden.ToString(), incidente.ToString()), (envio.Mensaje.Titulo, envio.Mensaje.Datos["idOrden"], envio.Mensaje.Datos["idIncidente"]));
        Assert.DoesNotContain("lat", envio.Mensaje.Datos.Keys);
        Assert.Contains(host.Notificaciones.Datos.EnviadasSnapshot(), e => e.Tipo == "OrdenAsignada" && e.IdCuenta == idAna && e.IdIncidente == incidente && e.Resultado == ResultadosNotificacion.Enviado);
        await Task.Delay(200);
        Assert.DoesNotContain(hubBeto!.Mensajes, m => m.Target == "OrdenCuadrillaAsignada");
    }
}
