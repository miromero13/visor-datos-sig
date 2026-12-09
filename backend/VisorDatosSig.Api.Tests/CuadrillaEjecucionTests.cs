using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// <c>POST /api/cuadrillas/ordenes/{id}/ejecutar</c> (plan Etapa 7; T22): only the owning crew, exactly once per
/// <c>Idempotency-Key</c>, Resuelto resolves the incident and lifts its restrictions; photo retention and account deletion.
/// </summary>
public sealed class CuadrillaEjecucionTests
{
    private const string OtraEjecucion = "Esta clave de idempotencia ya se usó con otra ejecución. Generá una clave nueva para una ejecución nueva.";
    private const string ClaveInvalida = "Idempotency-Key debe tener de 1 a 100 caracteres visibles, sin espacios.";
    private const string SinClave = "Falta la cabecera Idempotency-Key: generá una clave por ejecución y repetila en cada reintento.";
    private const string NoExiste = "La orden no existe.";

    private static async Task<(CuadrillasHost Host, string Cuadrilla, Guid IdCuadrilla, Guid Incidente, Guid Orden)> Preparar(int idTipo = CuadrillasHost.SumideroTapado)
    {
        var host = await CuadrillasHost.StartAsync();
        var (cuadrilla, idCuadrilla) = await host.Cuadrilla();
        var incidente = await host.IncidenteValidado(idTipo);
        var orden = await host.CrearOk(incidente, idCuadrilla);
        return (host, cuadrilla, idCuadrilla, incidente, orden);
    }

    [Fact]
    public async Task Resuelto_completes_the_order_resolves_the_incident_and_lifts_its_restrictions()
    {
        var (host, cuadrilla, idCuadrilla, incidente, orden) = await Preparar();
        await using var _ = host;
        var logs = new CapturedLogs();
        host.Host.App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().AddProvider(logs);
        var restricciones = host.Incidentes.Restricciones.Filas.Where(r => r.IdIncidente == incidente).ToList();
        Assert.NotEmpty(restricciones);
        Assert.All(restricciones, r => Assert.True(r.Activa));
        var (antes, tramosAntes) = await host.Incidentes.Ruta(cuadrilla, IncidentesHost.Origen, IncidentesHost.Destino);
        Assert.Equal("Ruta", antes);
        Assert.DoesNotContain(60L, tramosAntes); // the penalty of the drainage incident pushes the route away from 60
        var hub = await host.Hub(await host.Validador());
        await using var h = hub!;
        host.Reloj.Now = host.Reloj.Now.AddMinutes(30);

        var response = await host.Ejecutar(cuadrilla, orden, "clave-1", foto: TestImages.Jpeg());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("", CuadrillasHost.Replayed(response));
        var data = await CuadrillasHost.Data(response);
        Assert.Equal(("Completada", "Resuelto"), (data.GetProperty("orden").GetProperty("estado").GetString(), data.GetProperty("ejecucion").GetProperty("resultado").GetString()));
        var ejecucion = Assert.Single(host.Datos.EjecucionesSnapshot());
        Assert.Equal((orden, idCuadrilla, "clave-1", ResultadosEjecucion.Resuelto, "Sumidero destapado", IncidentesHost.SobreTramo60.Lat, IncidentesHost.SobreTramo60.Lon, DateTimeOffset.Parse("2026-12-09T14:15:00Z"), host.Reloj.Now),
            (ejecucion.IdOrden, ejecucion.IdCuenta!.Value, ejecucion.ClaveIdempotencia, ejecucion.Resultado, ejecucion.Observacion, ejecucion.Lat!.Value, ejecucion.Lon!.Value, ejecucion.FechaDispositivo, ejecucion.FechaRecepcion));
        var guardada = host.Datos.Orden(orden)!;
        Assert.Equal((EstadosOrden.Completada, host.Reloj.Now, ResultadosEjecucion.Resuelto), (guardada.Estado, guardada.FechaCierre!.Value, guardada.UltimoResultado));
        var resuelto = host.Incidentes.Incidentes.Get(incidente)!;
        Assert.Equal((EstadosIncidente.Resuelto, host.Reloj.Now), (resuelto.Estado, resuelto.FechaCierre!.Value));
        Assert.All(host.Incidentes.Restricciones.Filas.Where(r => r.IdIncidente == incidente), r => Assert.False(r.Activa));
        // The in-memory restrictions of the router are refreshed in the same request.
        var (_, tramosDespues) = await host.Incidentes.Ruta(cuadrilla, IncidentesHost.Origen, IncidentesHost.Destino);
        Assert.Contains(60L, tramosDespues);
        Assert.Contains(logs.Messages, m => m.Contains("AlertaIncidenteResuelto", StringComparison.Ordinal) && m.Contains($"incidente:{incidente}", StringComparison.Ordinal) && m.Contains($"orden:{orden}", StringComparison.Ordinal));
        Assert.Contains(logs.Messages, m => m.Contains("AlertaEjecucionCuadrillaRegistrada", StringComparison.Ordinal) && m.Contains(orden.ToString(), StringComparison.Ordinal));
        var cambio = await hub!.EsperarAsync("IncidenteEstadoCambiado", e => e.GetProperty("id").GetGuid() == incidente);
        Assert.Equal(("Validado", "Resuelto"), (cambio.GetProperty("estadoAnterior").GetString(), cambio.GetProperty("estado").GetString()));
        var levantada = await hub.EsperarAsync("RestriccionLevantada", e => e.GetProperty("idIncidente").GetGuid() == incidente);
        Assert.Equal(restricciones.Select(r => r.IdRestriccion).Order(), levantada.GetProperty("idsRestriccion").EnumerateArray().Select(x => x.GetInt64()).Order());
        var registrada = await hub.EsperarAsync("EjecucionCuadrillaRegistrada");
        Assert.Equal((orden, "Resuelto"), (registrada.GetProperty("orden").GetProperty("id").GetGuid(), registrada.GetProperty("ejecucion").GetProperty("resultado").GetString()));
        // The photo is stored without metadata.
        var archivo = Assert.Single(Directory.GetFiles(host.Incidentes.FotosPath));
        Assert.Equal(ejecucion.FotoClave, Path.GetFileName(archivo));
        Assert.False(TestImages.Contains(File.ReadAllBytes(archivo), TestImages.GpsMarker));
    }

    [Fact]
    public async Task Resuelto_runs_the_incident_state_change_hook()
    {
        var observador = new SpyObservador();
        await using var host = await CuadrillasHost.StartAsync(services: s => s.AddSingleton<IIncidenteObservador>(observador));
        var (cuadrilla, idCuadrilla) = await host.Cuadrilla();
        var incidente = await host.IncidenteValidado();
        var orden = await host.CrearOk(incidente, idCuadrilla);

        Assert.Equal(HttpStatusCode.Created, (await host.Ejecutar(cuadrilla, orden, "clave-1")).StatusCode);

        var (antes, despues) = Assert.Single(observador.Cambios, c => c.Despues.Estado == EstadosIncidente.Resuelto);
        Assert.Equal((incidente, EstadosIncidente.Validado), (antes.IdIncidente, antes.Estado));
        Assert.Equal(host.Incidentes.Incidentes.Get(incidente), despues);
    }

    private sealed class SpyObservador : IIncidenteObservador
    {
        public System.Collections.Concurrent.ConcurrentQueue<(Incidente Antes, Incidente Despues)> Cambios { get; } = new();
        public Task ReportadoAsync(Incidente incidente, TipoIncidente tipo, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task EstadoCambiadoAsync(Incidente antes, Incidente despues, TipoIncidente? tipo, CancellationToken cancellationToken)
        {
            Cambios.Enqueue((antes, despues));
            return Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData("NoResuelto")]
    [InlineData("Observado")]
    public async Task NoResuelto_and_Observado_keep_the_order_open_and_tell_the_validators(string resultado)
    {
        var (host, cuadrilla, _, incidente, orden) = await Preparar();
        await using var _ = host;
        var hub = await host.Hub(await host.Validador());
        await using var h = hub!;

        var response = await host.Ejecutar(cuadrilla, orden, "clave-1", resultado, "Hay que volver con la retroexcavadora");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal((EstadosOrden.Observada, resultado, (DateTimeOffset?)null), (host.Datos.Orden(orden)!.Estado, host.Datos.Orden(orden)!.UltimoResultado, host.Datos.Orden(orden)!.FechaCierre));
        Assert.Equal(EstadosIncidente.Validado, host.Incidentes.Incidentes.Get(incidente)!.Estado);
        Assert.All(host.Incidentes.Restricciones.Filas.Where(r => r.IdIncidente == incidente), r => Assert.True(r.Activa));
        var evento = await hub!.EsperarAsync("EjecucionCuadrillaRegistrada");
        Assert.Equal((resultado, "Hay que volver con la retroexcavadora", "Observada"),
            (evento.GetProperty("ejecucion").GetProperty("resultado").GetString(), evento.GetProperty("ejecucion").GetProperty("observacion").GetString(), evento.GetProperty("orden").GetProperty("estado").GetString()));

        // The crew can go back and finish it.
        Assert.Single((await CuadrillasHost.Data(await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/mis-ordenes", cuadrilla))).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Created, (await host.Ejecutar(cuadrilla, orden, "clave-2")).StatusCode);
        Assert.Equal(EstadosOrden.Completada, host.Datos.Orden(orden)!.Estado);
        Assert.Equal(EstadosIncidente.Resuelto, host.Incidentes.Incidentes.Get(incidente)!.Estado);
        var detalle = await CuadrillasHost.Data(await host.Host.Send(HttpMethod.Get, $"/api/cuadrillas/ordenes/{orden}", await host.Validador()));
        Assert.Equal([resultado, "Resuelto"], detalle.GetProperty("ejecuciones").EnumerateArray().Select(e => e.GetProperty("resultado").GetString()));
    }

    [Fact]
    public async Task A_retry_with_the_same_key_and_payload_returns_the_original_execution_and_stores_nothing()
    {
        var (host, cuadrilla, _, _, orden) = await Preparar();
        await using var _ = host;
        var logs = new CapturedLogs();
        host.Host.App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().AddProvider(logs);

        var primera = await host.Ejecutar(cuadrilla, orden, "clave-1", foto: TestImages.Jpeg());
        host.Reloj.Now = host.Reloj.Now.AddHours(3);
        var repetida = await host.Ejecutar(cuadrilla, orden, "clave-1", foto: TestImages.Jpeg());

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (primera.StatusCode, repetida.StatusCode));
        Assert.Equal(("", "true"), (CuadrillasHost.Replayed(primera), CuadrillasHost.Replayed(repetida)));
        var (a, b) = (await CuadrillasHost.Data(primera), await CuadrillasHost.Data(repetida));
        Assert.Equal(a.GetProperty("ejecucion").GetRawText(), b.GetProperty("ejecucion").GetRawText());
        Assert.Equal(a.GetProperty("orden").GetRawText(), b.GetProperty("orden").GetRawText());
        Assert.Single(host.Datos.EjecucionesSnapshot());
        Assert.Single(Directory.GetFiles(host.Incidentes.FotosPath));
        Assert.Single(logs.Messages, m => m.Contains("AlertaEjecucionCuadrillaRegistrada", StringComparison.Ordinal));
        Assert.Single(logs.Messages, m => m.Contains("AlertaIncidenteResuelto", StringComparison.Ordinal));
    }

    public static TheoryData<string, string?, string?, bool, string?, bool> OtrosPayloads => new()
    {
        { "resultado", "Observado", "Sumidero destapado", false, "2026-12-09T10:15:00-04:00", false },
        { "observacion", "Resuelto", "Otro texto", false, "2026-12-09T10:15:00-04:00", false },
        { "sin observacion", "Resuelto", null, false, "2026-12-09T10:15:00-04:00", false },
        { "gps", "Resuelto", "Sumidero destapado", true, "2026-12-09T10:15:00-04:00", false },
        { "fecha", "Resuelto", "Sumidero destapado", false, "2026-12-09T10:16:00-04:00", false },
        { "foto", "Resuelto", "Sumidero destapado", false, "2026-12-09T10:15:00-04:00", true },
    };

    [Theory]
    [MemberData(nameof(OtrosPayloads))]
    public async Task The_same_key_with_another_payload_is_422_and_stores_nothing(string caso, string? resultado, string? observacion, bool otroGps, string? fecha, bool conFoto)
    {
        var (host, cuadrilla, _, _, orden) = await Preparar();
        await using var _ = host;
        Assert.Equal(HttpStatusCode.Created, (await host.Ejecutar(cuadrilla, orden, "clave-1")).StatusCode);
        // Each variant differs from the first request in one field only.
        var otra = await host.Ejecutar(cuadrilla, orden, "clave-1", resultado, observacion, otroGps ? (-17.7802, -63.1791) : null, fecha, conFoto ? TestImages.Jpeg() : null);

        Assert.True(otra.StatusCode == HttpStatusCode.UnprocessableEntity, caso);
        Assert.Equal(OtraEjecucion, await AlertaHost.Detail(otra));
        Assert.Single(host.Datos.EjecucionesSnapshot());
        Assert.Equal(EstadosOrden.Completada, host.Datos.Orden(orden)!.Estado);
        Assert.Empty(Directory.GetFiles(host.Incidentes.FotosPath));
    }

    [Fact]
    public async Task The_same_key_on_another_order_is_another_execution()
    {
        var (host, cuadrilla, idCuadrilla, _, orden) = await Preparar();
        await using var _ = host;
        var otraOrden = await host.CrearOk(await host.IncidenteValidado(CuadrillasHost.CanalDesbordado), idCuadrilla);
        Assert.Equal(HttpStatusCode.Created, (await host.Ejecutar(cuadrilla, orden, "clave-1")).StatusCode);

        var otra = await host.Ejecutar(cuadrilla, otraOrden, "clave-1");

        Assert.Equal((HttpStatusCode.UnprocessableEntity, OtraEjecucion), (otra.StatusCode, await AlertaHost.Detail(otra)));
        Assert.Equal(EstadosOrden.Asignada, host.Datos.Orden(otraOrden)!.Estado);
    }

    [Fact]
    public async Task Keys_are_per_crew_account()
    {
        var (host, ana, _, _, ordenAna) = await Preparar();
        await using var _ = host;
        var (beto, idBeto) = await host.Cuadrilla();
        var ordenBeto = await host.CrearOk(await host.IncidenteValidado(CuadrillasHost.CanalDesbordado), idBeto);

        var deAna = await host.Ejecutar(ana, ordenAna, "misma-clave");
        var deBeto = await host.Ejecutar(beto, ordenBeto, "misma-clave");

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created), (deAna.StatusCode, deBeto.StatusCode));
        Assert.Equal(2, host.Datos.EjecucionesSnapshot().Length);
    }

    [Theory]
    [InlineData(null, SinClave)]
    [InlineData("", ClaveInvalida)]
    [InlineData("con espacio", ClaveInvalida)]
    [InlineData("con\ttab", ClaveInvalida)]
    public async Task A_missing_or_invalid_key_is_400_and_stores_nothing(string? clave, string detalle)
    {
        var (host, cuadrilla, _, incidente, orden) = await Preparar();
        await using var _ = host;

        var response = await host.Ejecutar(cuadrilla, orden, clave);

        Assert.Equal((HttpStatusCode.BadRequest, detalle), (response.StatusCode, await AlertaHost.Detail(response)));
        Assert.Empty(host.Datos.EjecucionesSnapshot());
        Assert.Equal(EstadosIncidente.Validado, host.Incidentes.Incidentes.Get(incidente)!.Estado);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Ejecutar(cuadrilla, orden, new string('a', 101))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await host.Ejecutar(cuadrilla, orden, new string('a', 100))).StatusCode);
    }

    [Fact]
    public async Task Simultaneous_retries_with_the_same_key_store_one_execution()
    {
        var (host, _, idCuadrilla, incidente, orden) = await Preparar();
        await using var _ = host;
        // One session per request (the same crew account signed in 8 times).
        var cuenta = host.Host.Store.Cuentas[idCuadrilla];
        var sesiones = new List<string>();
        for (var i = 0; i < 8; i++) sesiones.Add(await host.Host.SignInAs(cuenta));

        var respuestas = await Task.WhenAll(sesiones.Select(s => host.Ejecutar(s, orden, "clave-offline", foto: TestImages.Jpeg())));

        Assert.Equal([HttpStatusCode.Created, .. Enumerable.Repeat(HttpStatusCode.OK, 7)], respuestas.Select(r => r.StatusCode).OrderBy(c => c == HttpStatusCode.Created ? 0 : 1));
        var ids = await Task.WhenAll(respuestas.Select(async r => (await CuadrillasHost.Data(r)).GetProperty("ejecucion").GetProperty("id").GetGuid()));
        Assert.Single(ids.Distinct());
        Assert.Single(host.Datos.EjecucionesSnapshot());
        Assert.Single(Directory.GetFiles(host.Incidentes.FotosPath));
        Assert.Equal(EstadosIncidente.Resuelto, host.Incidentes.Incidentes.Get(incidente)!.Estado);
    }

    [Fact]
    public async Task A_crew_cannot_execute_another_crews_order_and_gets_404()
    {
        var (host, ana, _, incidente, orden) = await Preparar();
        await using var _ = host;
        var (beto, _) = await host.Cuadrilla();
        var (ciudadano, _) = await host.Incidentes.Ciudadano();

        var ajena = await host.Ejecutar(beto, orden, "clave-beto");
        var inexistente = await host.Ejecutar(beto, Guid.NewGuid(), "clave-beto-2");
        var validador = await host.Ejecutar(await host.Validador(), orden, "clave-v");
        var anonimo = await host.Host.Send(HttpMethod.Post, $"/api/cuadrillas/ordenes/{orden}/ejecutar");

        Assert.Equal((HttpStatusCode.NotFound, NoExiste), (ajena.StatusCode, await AlertaHost.Detail(ajena)));
        Assert.Equal((HttpStatusCode.NotFound, NoExiste), (inexistente.StatusCode, await AlertaHost.Detail(inexistente)));
        Assert.Equal(HttpStatusCode.Forbidden, validador.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Ejecutar(ciudadano, orden, "clave-c")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonimo.StatusCode);
        Assert.Empty(host.Datos.EjecucionesSnapshot());
        Assert.Equal(EstadosIncidente.Validado, host.Incidentes.Incidentes.Get(incidente)!.Estado);
        Assert.Equal(EstadosOrden.Asignada, host.Datos.Orden(orden)!.Estado);
        // The owner still can.
        Assert.Equal(HttpStatusCode.Created, (await host.Ejecutar(ana, orden, "clave-ana")).StatusCode);
    }

    [Fact]
    public async Task A_closed_order_admits_no_more_executions_but_a_retry_still_replays()
    {
        var (host, cuadrilla, _, _, orden) = await Preparar();
        await using var _ = host;
        Assert.Equal(HttpStatusCode.Created, (await host.Ejecutar(cuadrilla, orden, "clave-1")).StatusCode);

        var nueva = await host.Ejecutar(cuadrilla, orden, "clave-2", "Observado");
        var reintento = await host.Ejecutar(cuadrilla, orden, "clave-1");

        Assert.Equal((HttpStatusCode.Conflict, "La orden ya está Completada: no admite más ejecuciones."), (nueva.StatusCode, await AlertaHost.Detail(nueva)));
        Assert.Equal((HttpStatusCode.OK, "true"), (reintento.StatusCode, CuadrillasHost.Replayed(reintento)));
        Assert.Single(host.Datos.EjecucionesSnapshot());
    }

    [Fact]
    public async Task Resuelto_on_an_incident_already_closed_completes_the_order_and_leaves_the_incident()
    {
        var (host, cuadrilla, _, incidente, orden) = await Preparar();
        await using var _ = host;
        Assert.Equal(HttpStatusCode.OK, (await host.Incidentes.Accion(await host.Validador(), incidente, "resolver")).StatusCode);
        var cerrado = host.Incidentes.Incidentes.Get(incidente)!;
        host.Reloj.Now = host.Reloj.Now.AddHours(1);

        var response = await host.Ejecutar(cuadrilla, orden, "clave-1");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(EstadosOrden.Completada, host.Datos.Orden(orden)!.Estado);
        Assert.Equal(cerrado, host.Incidentes.Incidentes.Get(incidente));
    }

    [Theory]
    [InlineData(null, "Sumidero", false, "2026-12-09T10:15:00-04:00", "Indicá el resultado: Resuelto, NoResuelto u Observado.")]
    [InlineData("Arreglado", "Sumidero", false, "2026-12-09T10:15:00-04:00", "Indicá el resultado: Resuelto, NoResuelto u Observado.")]
    [InlineData("Resuelto", null, true, "2026-12-09T10:15:00-04:00", null)]
    [InlineData("Resuelto", "Sumidero", false, null, "Indicá fechaDispositivo en formato ISO 8601 con zona horaria (por ejemplo 2026-12-09T10:15:00-04:00).")]
    [InlineData("Resuelto", "Sumidero", false, "ayer", "Indicá fechaDispositivo en formato ISO 8601 con zona horaria (por ejemplo 2026-12-09T10:15:00-04:00).")]
    [InlineData("Resuelto", "Sumidero", false, "2026-12-09T10:15:00", "Indicá fechaDispositivo en formato ISO 8601 con zona horaria (por ejemplo 2026-12-09T10:15:00-04:00).")]
    public async Task Invalid_executions_are_400_and_a_missing_gps_is_accepted(string? resultado, string? observacion, bool sinGps, string? fecha, string? detalle)
    {
        var (host, cuadrilla, _, _, orden) = await Preparar();
        await using var _ = host;

        var response = await host.Ejecutar(cuadrilla, orden, "clave-1", resultado, observacion, fechaDispositivo: fecha, sinGps: sinGps);

        if (detalle is null)
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var e = Assert.Single(host.Datos.EjecucionesSnapshot());
            Assert.Equal(((double?)null, (double?)null, (string?)null), (e.Lat, e.Lon, e.Observacion));
            return;
        }
        Assert.Equal((HttpStatusCode.BadRequest, detalle), (response.StatusCode, await AlertaHost.Detail(response)));
        Assert.Empty(host.Datos.EjecucionesSnapshot());
    }

    [Fact]
    public async Task Invalid_gps_photo_observation_or_body_are_400()
    {
        var (host, cuadrilla, _, _, orden) = await Preparar();
        await using var _ = host;

        var gps = await host.Ejecutar(cuadrilla, orden, "c1", gps: (-95, -63.18));
        var observacion = await host.Ejecutar(cuadrilla, orden, "c2", observacion: new string('x', 501));
        var foto = await host.Ejecutar(cuadrilla, orden, "c3", foto: [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13]);
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/cuadrillas/ordenes/{orden}/ejecutar") { Content = System.Net.Http.Json.JsonContent.Create(new { resultado = "Resuelto" }) };
        request.Headers.Authorization = new("Bearer", cuadrilla);
        request.Headers.Add("Idempotency-Key", "c4");
        var json = await host.Host.Client.SendAsync(request);
        var soloLat = new MultipartFormDataContent { { new StringContent("Resuelto"), "resultado" }, { new StringContent("-17.78"), "lat" }, { new StringContent("2026-12-09T10:15:00Z"), "fechaDispositivo" } };
        var mitad = new HttpRequestMessage(HttpMethod.Post, $"/api/cuadrillas/ordenes/{orden}/ejecutar") { Content = soloLat };
        mitad.Headers.Authorization = new("Bearer", cuadrilla);
        mitad.Headers.Add("Idempotency-Key", "c5");
        var unaCoordenada = await host.Host.Client.SendAsync(mitad);

        Assert.Equal((HttpStatusCode.BadRequest, "Indicá la ubicación GPS con lat y lon (las dos o ninguna)."), (gps.StatusCode, await AlertaHost.Detail(gps)));
        Assert.Equal((HttpStatusCode.BadRequest, "La observación puede tener hasta 500 caracteres."), (observacion.StatusCode, await AlertaHost.Detail(observacion)));
        Assert.Equal((HttpStatusCode.BadRequest, "La foto debe ser una imagen JPEG, PNG o WebP."), (foto.StatusCode, await AlertaHost.Detail(foto)));
        Assert.Equal((HttpStatusCode.BadRequest, "Mandá la ejecución como multipart/form-data."), (json.StatusCode, await AlertaHost.Detail(json)));
        Assert.Equal((HttpStatusCode.BadRequest, "Indicá la ubicación GPS con lat y lon (las dos o ninguna)."), (unaCoordenada.StatusCode, await AlertaHost.Detail(unaCoordenada)));
        Assert.Empty(host.Datos.EjecucionesSnapshot());
        Assert.Empty(Directory.GetFiles(host.Incidentes.FotosPath));
    }

    [Fact]
    public async Task The_execution_photo_is_for_validators_admins_and_the_owning_crew()
    {
        var (host, cuadrilla, _, _, orden) = await Preparar();
        await using var _ = host;
        var (otra, _) = await host.Cuadrilla();
        var (ciudadano, _) = await host.Incidentes.Ciudadano();
        var (admin, _) = await host.Incidentes.ConRoles(RolesAlerta.Administrador);
        var id = (await CuadrillasHost.Data(await host.Ejecutar(cuadrilla, orden, "clave-1", foto: TestImages.Jpeg()))).GetProperty("ejecucion").GetProperty("id").GetGuid();
        var ruta = $"/api/cuadrillas/ejecuciones/{id}/foto";

        foreach (var bearer in new[] { await host.Validador(), admin, cuadrilla })
        {
            var ok = await host.Host.Send(HttpMethod.Get, ruta, bearer);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            Assert.Equal("image/jpeg", ok.Content.Headers.ContentType?.MediaType);
            Assert.Equal("nosniff", string.Join(",", ok.Headers.GetValues("X-Content-Type-Options")));
            Assert.False(TestImages.Contains(await ok.Content.ReadAsByteArrayAsync(), TestImages.GpsMarker));
        }
        var ajena = await host.Host.Send(HttpMethod.Get, ruta, otra);
        Assert.Equal((HttpStatusCode.NotFound, "La ejecución no existe."), (ajena.StatusCode, await AlertaHost.Detail(ajena)));
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Get, ruta, ciudadano)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Host.Send(HttpMethod.Get, $"/api/cuadrillas/ejecuciones/{Guid.NewGuid()}/foto", await host.Validador())).StatusCode);
    }

    [Fact]
    public async Task Incident_photos_keep_their_key_format_and_endpoint_next_to_execution_photos()
    {
        var (host, cuadrilla, _, _, orden) = await Preparar();
        await using var _ = host;
        var (ciudadano, _) = await host.Incidentes.Ciudadano();
        var reporte = await host.Incidentes.ReportarOk(ciudadano, CuadrillasHost.Bache, IncidentesHost.SobreTramo60, foto: TestImages.Jpeg());
        Assert.Equal(HttpStatusCode.Created, (await host.Ejecutar(cuadrilla, orden, "clave-1", foto: TestImages.Jpeg())).StatusCode);

        var claveIncidente = host.Incidentes.Incidentes.Get(reporte)!.FotoClave!;
        var claveEjecucion = Assert.Single(host.Datos.EjecucionesSnapshot()).FotoClave!;

        Assert.Matches($"^incidente_{reporte:N}_[0-9a-f]{{32}}\\.jpg$", claveIncidente);
        Assert.Matches("^ejecucion_[0-9a-f]{32}_[0-9a-f]{32}\\.jpg$", claveEjecucion);
        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Get, $"/api/incidentes/{reporte}/foto", await host.Validador())).StatusCode);
    }

    [Fact]
    public async Task Retention_deletes_execution_photos_after_90_days_and_keeps_the_execution()
    {
        var (host, cuadrilla, _, _, orden) = await Preparar();
        await using var _ = host;
        var respuesta = await host.Ejecutar(cuadrilla, orden, "clave-1", "NoResuelto", foto: TestImages.Jpeg());
        var id = (await CuadrillasHost.Data(respuesta)).GetProperty("ejecucion").GetProperty("id").GetGuid();
        var antes = Assert.Single(host.Datos.EjecucionesSnapshot());
        var archivo = Path.Combine(host.Incidentes.FotosPath, antes.FotoClave!);
        Assert.True(File.Exists(archivo));

        host.Reloj.Now = antes.FechaRecepcion.AddDays(90).AddSeconds(-1);
        Assert.Equal(0, await host.Notificaciones.Retencion.EjecutarAsync());
        Assert.True(File.Exists(archivo));

        host.Reloj.Now = antes.FechaRecepcion.AddDays(90).AddSeconds(1);
        Assert.Equal(1, await host.Notificaciones.Retencion.EjecutarAsync());

        Assert.False(File.Exists(archivo));
        Assert.Equal(antes with { FotoEliminadaEn = host.Reloj.Now }, Assert.Single(host.Datos.EjecucionesSnapshot()));
        var foto = await host.Host.Send(HttpMethod.Get, $"/api/cuadrillas/ejecuciones/{id}/foto", await host.Validador());
        Assert.Equal((HttpStatusCode.NotFound, "La ejecución no tiene foto."), (foto.StatusCode, await AlertaHost.Detail(foto)));
        Assert.Equal(0, await host.Notificaciones.Retencion.EjecutarAsync());
    }

    [Fact]
    public async Task Deleting_a_crew_account_cancels_its_open_orders_and_keeps_the_history_anonymous()
    {
        var (host, cuadrilla, idCuadrilla, incidente, abierta) = await Preparar();
        await using var _ = host;
        var otroIncidente = await host.IncidenteValidado(CuadrillasHost.CanalDesbordado);
        var cerrada = await host.CrearOk(otroIncidente, idCuadrilla);
        Assert.Equal(HttpStatusCode.Created, (await host.Ejecutar(cuadrilla, cerrada, "clave-1", foto: TestImages.Jpeg())).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await host.Ejecutar(cuadrilla, abierta, "clave-2", "Observado", "Falta material")).StatusCode);
        var ejecucionesAntes = host.Datos.EjecucionesSnapshot();
        host.Reloj.Now = host.Reloj.Now.AddDays(1);

        var response = await host.Host.Send(HttpMethod.Delete, "/api/cuentas/yo", cuadrilla);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var a = host.Datos.Orden(abierta)!;
        var c = host.Datos.Orden(cerrada)!;
        Assert.Equal((EstadosOrden.Cancelada, (Guid?)null, host.Reloj.Now, host.Reloj.Now), (a.Estado, a.IdCuenta, a.FechaCierre!.Value, a.CuentaDesvinculadaEn!.Value));
        Assert.Equal((EstadosOrden.Completada, (Guid?)null, host.Reloj.Now), (c.Estado, c.IdCuenta, c.CuentaDesvinculadaEn!.Value));
        var despues = host.Datos.EjecucionesSnapshot();
        Assert.Equal(ejecucionesAntes.Select(e => e with { IdCuenta = null, CuentaDesvinculadaEn = host.Reloj.Now }), despues);
        Assert.Single(Directory.GetFiles(host.Incidentes.FotosPath)); // photos follow the 90-day retention, like incident photos
        Assert.Equal(EstadosIncidente.Validado, host.Incidentes.Incidentes.Get(incidente)!.Estado);
        var lista = await CuadrillasHost.Data(await host.Host.Send(HttpMethod.Get, "/api/cuadrillas/ordenes", await host.Validador()));
        Assert.All(lista.GetProperty("items").EnumerateArray(), i => Assert.Equal(JsonValueKind.Null, i.GetProperty("cuadrilla").ValueKind));
        // The incident can get a new order for another crew.
        var (_, otra) = await host.Cuadrilla();
        Assert.Equal(HttpStatusCode.Created, (await host.Crear(await host.Validador(), incidente, otra)).StatusCode);
    }
}
