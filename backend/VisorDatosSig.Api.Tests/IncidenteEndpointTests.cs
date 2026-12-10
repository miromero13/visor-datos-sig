using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// Incidents (Etapa 5, PT-18, PT-19, PT-41, PT-42): citizen report, own reports, public map, team inbox, photos,
/// explicit state machine, derivation, durations, admin catalog and account deletion. In-memory storage, real graph.
/// </summary>
public sealed class IncidenteEndpointTests
{
    private static readonly (double Lat, double Lon) Punto = IncidentesHost.SobreTramo60;
    private const int Bache = 6;
    private const int BasuraAcumulada = 9;
    private const int CalleAnegada = 1;
    private const int CalleBloqueada = 5;
    private const int CableCaido = 13;

    // ---- Reporte ciudadano ----

    [Fact]
    public async Task Reporting_without_an_Alerta_session_is_rejected_with_401_V14()
    {
        await using var host = await IncidentesHost.StartAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Reportar(null, Bache, Punto)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Get(null, "/api/incidentes/mios")).StatusCode);
        // A water-module token is not an Alerta session.
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Reportar("token-del-modulo-de-agua", Bache, Punto)).StatusCode);
        Assert.Empty(host.Incidentes.Filas);
    }

    [Fact]
    public async Task A_citizen_report_is_stored_as_pending_with_a_tracking_code()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (token, cuenta) = await host.Ciudadano();

        var response = await host.Reportar(token, Bache, Punto, "Bache grande frente al mercado");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var data = await IncidentesHost.Data(response);
        Assert.Matches(new Regex("^AC-[0-9A-HJKMNP-TV-Z]{5}-[0-9A-HJKMNP-TV-Z]{5}$"), data.GetProperty("codigoSeguimiento").GetString());
        Assert.Equal("Pendiente", data.GetProperty("estado").GetString());
        Assert.Equal("Bache", data.GetProperty("tipo").GetString());
        Assert.Equal("TransitoVias", data.GetProperty("categoria").GetString());
        Assert.False(data.GetProperty("tieneFoto").GetBoolean());
        var fila = Assert.Single(host.Incidentes.Filas.Values);
        Assert.Equal((EstadosIncidente.Pendiente, cuenta, OrigenesIncidente.Ciudadano, Bache), (fila.Estado, fila.IdCuentaReportante, fila.Origen, fila.IdTipo));
        Assert.Equal((Punto.Lat, Punto.Lon), (fila.Lat, fila.Lon));
        Assert.Equal("Bache grande frente al mercado", fila.Descripcion);
        Assert.Equal(host.Reloj.Now, fila.FechaReporte);
        Assert.Null(fila.VigenteHasta);
        Assert.Equal((long)FakeH3.Celda, fila.CeldaH3);
    }

    [Fact]
    public async Task An_invalid_report_is_rejected_and_nothing_is_stored()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (token, _) = await host.Ciudadano();

        var tipo = await host.Reportar(token, 99, Punto);
        Assert.Equal(HttpStatusCode.BadRequest, tipo.StatusCode);
        Assert.Equal("Elegí un tipo de incidente del catálogo.", await AlertaHost.Detail(tipo));

        var lugar = await host.Reportar(token, Bache, (95, -63.18));
        Assert.Equal(HttpStatusCode.BadRequest, lugar.StatusCode);
        Assert.Equal("Indicá la ubicación del incidente con lat y lon.", await AlertaHost.Detail(lugar));

        var larga = await host.Reportar(token, Bache, Punto, new string('a', 501));
        Assert.Equal(HttpStatusCode.BadRequest, larga.StatusCode);
        Assert.Equal("La descripción puede tener hasta 500 caracteres.", await AlertaHost.Detail(larga));

        var html = await host.Reportar(token, Bache, Punto, foto: Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>"), fotoNombre: "foto.jpg");
        Assert.Equal(HttpStatusCode.BadRequest, html.StatusCode);
        Assert.Equal("La foto debe ser una imagen JPEG, PNG o WebP.", await AlertaHost.Detail(html));

        Assert.Empty(host.Incidentes.Filas);
        Assert.Empty(Directory.GetFiles(host.FotosPath));
    }

    [Fact]
    public async Task Reports_are_rate_limited_per_account()
    {
        await using var host = await IncidentesHost.StartAsync(settings: new Dictionary<string, string?> { ["RateLimits:Incidentes:PermitLimit"] = "2" });
        var (ana, _) = await host.Ciudadano();
        var (luis, _) = await host.Ciudadano();

        Assert.Equal(HttpStatusCode.Created, (await host.Reportar(ana, Bache, Punto)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await host.Reportar(ana, Bache, Punto)).StatusCode);
        var tercero = await host.Reportar(ana, Bache, Punto);
        Assert.Equal(HttpStatusCode.TooManyRequests, tercero.StatusCode);
        Assert.Equal(AccountRateLimits.RejectedDetail, await AlertaHost.Detail(tercero));
        Assert.True(tercero.Headers.Contains("Retry-After"));
        // Another account keeps its own budget.
        Assert.Equal(HttpStatusCode.Created, (await host.Reportar(luis, Bache, Punto)).StatusCode);
        Assert.Equal(3, host.Incidentes.Filas.Count);
    }

    [Fact]
    public async Task A_photo_is_stored_privately_without_metadata()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (token, _) = await host.Ciudadano();

        var id = await host.ReportarOk(token, Bache, Punto, foto: TestImages.Jpeg());

        var fila = host.Incidentes.Get(id)!;
        Assert.NotNull(fila.FotoClave);
        var archivo = Assert.Single(Directory.GetFiles(host.FotosPath));
        Assert.Equal(fila.FotoClave, Path.GetFileName(archivo));
        var guardado = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(archivo));
        Assert.DoesNotContain(TestImages.GpsMarker, guardado);
        Assert.DoesNotContain(TestImages.XmpMarker, guardado);
        Assert.DoesNotContain(TestImages.CommentMarker, guardado);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead, File.GetUnixFileMode(archivo));
    }

    [Fact]
    public async Task My_reports_list_only_the_accounts_own_reports()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ana, _) = await host.Ciudadano();
        var (luis, _) = await host.Ciudadano();
        var propio = await host.ReportarOk(ana, Bache, Punto);
        await host.ReportarOk(luis, BasuraAcumulada, Punto);

        var response = await host.Get(ana, "/api/incidentes/mios");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var item = Assert.Single((await IncidentesHost.Data(response)).GetProperty("items").EnumerateArray());
        Assert.Equal(propio, item.GetProperty("id").GetGuid());
        Assert.Equal("Pendiente", item.GetProperty("estado").GetString());
        Assert.Equal(host.Incidentes.Get(propio)!.CodigoSeguimiento, item.GetProperty("codigoSeguimiento").GetString());
    }

    // ---- Mapa público ----

    [Fact]
    public async Task Pending_reports_are_not_public_and_validated_ones_are_without_photo_or_account_V27()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, cuenta) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var pendiente = await host.ReportarOk(ciudadano, Bache, Punto, "texto del ciudadano", TestImages.Jpeg());
        var validado = await host.ReportarOk(ciudadano, BasuraAcumulada, Punto, "otro texto", TestImages.Jpeg());
        var rechazado = await host.ReportarOk(ciudadano, Bache, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, validado, "validar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, rechazado, "rechazar")).StatusCode);

        var response = await host.Get(null, "/api/public/incidentes?bbox=-63.19,-17.79,-63.17,-17.77");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await IncidentesHost.Data(response);
        Assert.Equal("FeatureCollection", data.GetProperty("type").GetString());
        var feature = Assert.Single(data.GetProperty("features").EnumerateArray());
        Assert.Equal(validado, feature.GetProperty("id").GetGuid());
        Assert.Equal("Point", feature.GetProperty("geometry").GetProperty("type").GetString());
        var p = feature.GetProperty("properties");
        Assert.Equal(("Validado", "Basura acumulada", "ServiciosLimpieza"), (p.GetProperty("estado").GetString(), p.GetProperty("tipo").GetString(), p.GetProperty("categoria").GetString()));
        Assert.Equal(JsonValueKind.Null, p.GetProperty("derivadoA").ValueKind);
        var json = await response.Content.ReadAsStringAsync();
        foreach (var privado in new[] { "foto", "Foto", "cuenta", "Cuenta", "codigoSeguimiento", "descripcion", cuenta.ToString(), pendiente.ToString(), "texto" })
            Assert.DoesNotContain(privado, json);

        // Outside the box nothing; an unknown category or a bad box is a 400.
        Assert.Empty((await IncidentesHost.Data(await host.Get(null, "/api/public/incidentes?bbox=-64,-18,-63.5,-17.9"))).GetProperty("features").EnumerateArray());
        Assert.Empty((await IncidentesHost.Data(await host.Get(null, "/api/public/incidentes?categoria=Riesgo"))).GetProperty("features").EnumerateArray());
        Assert.Single((await IncidentesHost.Data(await host.Get(null, "/api/public/incidentes?categoria=ServiciosLimpieza"))).GetProperty("features").EnumerateArray());
        var malaCategoria = await host.Get(null, "/api/public/incidentes?categoria=Otra");
        Assert.Equal(HttpStatusCode.BadRequest, malaCategoria.StatusCode);
        Assert.Equal("Categoría no válida. Usá AguaDrenaje, TransitoVias, ServiciosLimpieza o Riesgo.", await AlertaHost.Detail(malaCategoria));
        var malBbox = await host.Get(null, "/api/public/incidentes?bbox=1,2,3");
        Assert.Equal(HttpStatusCode.BadRequest, malBbox.StatusCode);
        Assert.Equal("bbox debe ser minLon,minLat,maxLon,maxLat en grados (WGS 84).", await AlertaHost.Detail(malBbox));
    }

    [Fact]
    public async Task The_public_catalog_lists_the_15_types_with_the_safety_notice_and_no_unverified_numbers()
    {
        await using var host = await IncidentesHost.StartAsync();
        var response = await host.Get(null, "/api/public/tipos-incidente");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await IncidentesHost.Data(response);
        var categorias = data.GetProperty("categorias").EnumerateArray().ToArray();
        Assert.Equal(["AguaDrenaje", "TransitoVias", "ServiciosLimpieza", "Riesgo"], categorias.Select(c => c.GetProperty("categoria").GetString()));
        Assert.Equal(["Agua y drenaje", "Tránsito y vías", "Servicios y limpieza", "Riesgo"], categorias.Select(c => c.GetProperty("nombre").GetString()));
        var tipos = categorias.SelectMany(c => c.GetProperty("tipos").EnumerateArray()).ToArray();
        Assert.Equal(15, tipos.Length);
        var cable = tipos.Single(t => t.GetProperty("idTipo").GetInt32() == CableCaido);
        Assert.Equal(("Cable caído", "Bloqueo", 24, true, true), (cable.GetProperty("nombre").GetString(), cable.GetProperty("restriccionRuteo").GetString(), cable.GetProperty("vigenciaPorDefectoHoras").GetInt32(), cable.GetProperty("vigenciaHastaResolver").GetBoolean(), cable.GetProperty("muestraAvisoSeguridad").GetBoolean()));
        Assert.Equal(["Cable caído", "Incendio de pastizal o basura", "Poste en riesgo"], tipos.Where(t => t.GetProperty("muestraAvisoSeguridad").GetBoolean()).Select(t => t.GetProperty("nombre").GetString()));
        var aviso = data.GetProperty("avisoSeguridad");
        Assert.Equal(CatalogoIncidentes.AvisoSeguridad, aviso.GetProperty("texto").GetString());
        // Emergency numbers are pending verification (P13): none is published.
        Assert.Empty(aviso.GetProperty("numerosEmergencia").EnumerateArray());
        Assert.False(aviso.GetProperty("numerosVerificados").GetBoolean());
    }

    // ---- Bandeja y fotos (equipo) ----

    [Fact]
    public async Task Photos_download_only_for_the_team_without_exif_V15()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var id = await host.ReportarOk(ciudadano, Bache, Punto, foto: TestImages.Jpeg());
        var ruta = $"/api/incidentes/{id}/foto";

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Get(null, ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(ciudadano, ruta)).StatusCode);
        foreach (var rol in new[] { RolesAlerta.Validador, RolesAlerta.Cuadrilla, RolesAlerta.Administrador })
        {
            var (token, _) = await host.ConRoles(rol);
            var response = await host.Get(token, ruta);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
            var bytes = await response.Content.ReadAsByteArrayAsync();
            Assert.Equal([0xFF, 0xD8], bytes[..2]);
            Assert.DoesNotContain(TestImages.GpsMarker, Encoding.Latin1.GetString(bytes));
        }

        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var sinFoto = await host.ReportarOk(ciudadano, Bache, Punto);
        var noHay = await host.Get(validador, $"/api/incidentes/{sinFoto}/foto");
        Assert.Equal(HttpStatusCode.NotFound, noHay.StatusCode);
        Assert.Equal("El incidente no tiene foto.", await AlertaHost.Detail(noHay));
    }

    [Fact]
    public async Task The_team_inbox_filters_and_a_citizen_cannot_read_it()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, cuenta) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var bache = await host.ReportarOk(ciudadano, Bache, Punto, foto: TestImages.Jpeg());
        host.Reloj.Now = host.Reloj.Now.AddMinutes(1);
        var basura = await host.ReportarOk(ciudadano, BasuraAcumulada, Punto);
        host.Reloj.Now = host.Reloj.Now.AddMinutes(1);
        var otro = await host.ReportarOk(ciudadano, Bache, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, otro, "rechazar", new { motivo = "Duplicado" })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(ciudadano, "/api/incidentes")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Get(null, "/api/incidentes")).StatusCode);

        // Default: pending, newest first.
        var bandeja = await IncidentesHost.Data(await host.Get(validador, "/api/incidentes"));
        Assert.Equal([basura, bache], bandeja.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()));
        Assert.Equal(2, bandeja.GetProperty("total").GetInt32());
        var primero = bandeja.GetProperty("items")[1];
        Assert.Equal($"/api/incidentes/{bache}/foto", primero.GetProperty("fotoUrl").GetString());
        Assert.DoesNotContain(cuenta.ToString(), bandeja.GetRawText());

        var porCategoria = await IncidentesHost.Data(await host.Get(validador, "/api/incidentes?categoria=ServiciosLimpieza"));
        Assert.Equal([basura], porCategoria.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()));
        var porEstado = await IncidentesHost.Data(await host.Get(validador, "/api/incidentes?estado=Rechazado,Pendiente&idTipo=6"));
        Assert.Equal([otro, bache], porEstado.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()));
        var malEstado = await host.Get(validador, "/api/incidentes?estado=Borrado");
        Assert.Equal(HttpStatusCode.BadRequest, malEstado.StatusCode);
        Assert.Equal("Estado no válido: Borrado. Estados: Pendiente, Validado, Derivado, Resuelto, Expirado, Rechazado, Fusionado.", await AlertaHost.Detail(malEstado));
    }

    // ---- Máquina de estados ----

    [Fact]
    public void The_state_machine_has_exactly_the_transitions_of_the_plan()
    {
        Assert.Equal(
            [
                ("Pendiente", AccionIncidente.Validar, "Validado"), ("Pendiente", AccionIncidente.Rechazar, "Rechazado"),
                ("Pendiente", AccionIncidente.Fusionar, "Fusionado"), ("Pendiente", AccionIncidente.Evidencia, "Pendiente"),
                ("Validado", AccionIncidente.Derivar, "Derivado"), ("Validado", AccionIncidente.Resolver, "Resuelto"),
                ("Validado", AccionIncidente.Expirar, "Expirado"), ("Validado", AccionIncidente.Evidencia, "Validado"),
                ("Derivado", AccionIncidente.Evidencia, "Derivado"), ("Derivado", AccionIncidente.Resolver, "Resuelto"),
                ("Derivado", AccionIncidente.Expirar, "Expirado")
            ],
            MaquinaEstadosIncidente.Todas.ToArray());
        foreach (var final in new[] { "Resuelto", "Expirado", "Rechazado", "Fusionado" })
            Assert.All(Enum.GetValues<AccionIncidente>(), a => Assert.Null(MaquinaEstadosIncidente.Destino(final, a)));
    }

    [Fact]
    public async Task Illegal_transitions_return_409_and_change_nothing()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var entidad = await CrearEntidad(host);
        var id = await host.ReportarOk(ciudadano, Bache, Punto);

        async Task Conflicto(string accion, object? body, string detalle)
        {
            var antes = host.Incidentes.Get(id);
            var response = await host.Accion(validador, id, accion, body);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(detalle, await AlertaHost.Detail(response));
            Assert.Equal(antes, host.Incidentes.Get(id));
        }

        await Conflicto("resolver", null, "No se puede resolver un incidente en estado Pendiente.");
        await Conflicto("derivar", new { idEntidad = entidad }, "No se puede derivar un incidente en estado Pendiente.");
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "rechazar")).StatusCode);
        await Conflicto("validar", null, "No se puede validar un incidente en estado Rechazado.");
        await Conflicto("rechazar", null, "No se puede rechazar un incidente en estado Rechazado.");
        await Conflicto("resolver", null, "No se puede resolver un incidente en estado Rechazado.");

        var otro = await host.ReportarOk(ciudadano, Bache, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, otro, "validar")).StatusCode);
        var revalidar = await host.Accion(validador, otro, "validar");
        Assert.Equal(HttpStatusCode.Conflict, revalidar.StatusCode);
        Assert.Equal("No se puede validar un incidente en estado Validado.", await AlertaHost.Detail(revalidar));
        // Merging into a rejected incident is illegal too.
        var tercero = await host.ReportarOk(ciudadano, Bache, Punto);
        var fusion = await host.Accion(validador, tercero, "fusionar", new { idIncidenteDestino = id });
        Assert.Equal(HttpStatusCode.Conflict, fusion.StatusCode);
        Assert.Equal("No se puede fusionar con un incidente en estado Rechazado.", await AlertaHost.Detail(fusion));
        Assert.Equal(EstadosIncidente.Pendiente, host.Incidentes.Get(tercero)!.Estado);

        Assert.Equal(HttpStatusCode.NotFound, (await host.Accion(validador, Guid.NewGuid(), "validar")).StatusCode);
    }

    [Fact]
    public async Task Only_validators_and_administrators_change_states_and_a_citizen_gets_403()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (cuadrilla, _) = await host.ConRoles(RolesAlerta.Cuadrilla);
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);
        var id = await host.ReportarOk(ciudadano, Bache, Punto);

        foreach (var accion in new[] { "validar", "rechazar", "derivar", "fusionar" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await host.Accion(ciudadano, id, accion)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await host.Accion(cuadrilla, id, accion)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Accion(ciudadano, id, "resolver")).StatusCode);
        Assert.Equal(EstadosIncidente.Pendiente, host.Incidentes.Get(id)!.Estado);

        Assert.Equal(HttpStatusCode.OK, (await host.Accion(admin, id, "validar")).StatusCode);
        // A crew resolves (plan: "cuadrilla o validador").
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(cuadrilla, id, "resolver")).StatusCode);
        Assert.Equal(EstadosIncidente.Resuelto, host.Incidentes.Get(id)!.Estado);
    }

    // ---- Vigencias (D31, V25) ----

    [Fact]
    public async Task The_initial_duration_comes_from_the_type_and_the_validator_can_adjust_it_V25()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, idValidador) = await host.ConRoles(RolesAlerta.Validador);
        var ahora = host.Reloj.Now;

        var porDefecto = await host.ReportarOk(ciudadano, Bache, Punto);
        var response = await host.Accion(validador, porDefecto, "validar");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ahora.AddHours(720), host.Incidentes.Get(porDefecto)!.VigenteHasta);
        Assert.Equal(ahora.AddHours(720), (await IncidentesHost.Data(response)).GetProperty("incidente").GetProperty("vigenteHasta").GetDateTimeOffset());
        Assert.Equal((idValidador, ahora), (host.Incidentes.Get(porDefecto)!.IdValidador, host.Incidentes.Get(porDefecto)!.FechaValidacion));

        var ajustada = await host.ReportarOk(ciudadano, Bache, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, ajustada, "validar", new { vigenciaHoras = 48 })).StatusCode);
        Assert.Equal(ahora.AddHours(48), host.Incidentes.Get(ajustada)!.VigenteHasta);

        var fecha = await host.ReportarOk(ciudadano, Bache, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, fecha, "validar", new { vigenteHasta = ahora.AddDays(3) })).StatusCode);
        Assert.Equal(ahora.AddDays(3), host.Incidentes.Get(fecha)!.VigenteHasta);

        // The validator may also correct the type: the default duration is the one of the confirmed type.
        var corregido = await host.ReportarOk(ciudadano, Bache, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, corregido, "validar", new { idTipo = BasuraAcumulada })).StatusCode);
        Assert.Equal((BasuraAcumulada, ahora.AddHours(168)), (host.Incidentes.Get(corregido)!.IdTipo, host.Incidentes.Get(corregido)!.VigenteHasta));

        // "Hasta resolver" only for the types that allow it (calle bloqueada, árbol caído, cable caído).
        var bloqueada = await host.ReportarOk(ciudadano, CalleBloqueada, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, bloqueada, "validar", new { hastaResolver = true })).StatusCode);
        Assert.Null(host.Incidentes.Get(bloqueada)!.VigenteHasta);

        var noAdmite = await host.ReportarOk(ciudadano, Bache, Punto);
        var rechazo = await host.Accion(validador, noAdmite, "validar", new { hastaResolver = true });
        Assert.Equal(HttpStatusCode.BadRequest, rechazo.StatusCode);
        Assert.Equal("El tipo Bache no admite vigencia hasta resolver: indicá la vigencia en horas.", await AlertaHost.Detail(rechazo));
        var cero = await host.Accion(validador, noAdmite, "validar", new { vigenciaHoras = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, cero.StatusCode);
        Assert.Equal("La vigencia debe ser de más de 0 horas y hasta 8760 horas (un año).", await AlertaHost.Detail(cero));
        var pasada = await host.Accion(validador, noAdmite, "validar", new { vigenteHasta = ahora.AddHours(-1) });
        Assert.Equal(HttpStatusCode.BadRequest, pasada.StatusCode);
        Assert.Equal("La vigencia debe terminar en el futuro.", await AlertaHost.Detail(pasada));
        var dos = await host.Accion(validador, noAdmite, "validar", new { vigenciaHoras = 5, vigenteHasta = ahora.AddDays(1) });
        Assert.Equal(HttpStatusCode.BadRequest, dos.StatusCode);
        Assert.Equal("Indicá una sola vigencia: vigenciaHoras, vigenteHasta o hastaResolver.", await AlertaHost.Detail(dos));
        Assert.Equal(EstadosIncidente.Pendiente, host.Incidentes.Get(noAdmite)!.Estado);
    }

    // ---- Derivación (D27, D28; V23, V24) ----

    [Fact]
    public async Task A_derived_incident_is_public_with_the_entity_label_and_official_link_V23()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var entidad = await CrearEntidad(host, "Entidad de prueba", "https://entidad.example.org/reclamos", "Formulario de reclamos");
        var id = await host.ReportarOk(ciudadano, BasuraAcumulada, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar")).StatusCode);
        var vigenciaAntes = host.Incidentes.Get(id)!.VigenteHasta;

        var response = await host.Accion(validador, id, "derivar", new { idEntidad = entidad });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var fila = host.Incidentes.Get(id)!;
        Assert.Equal((EstadosIncidente.Derivado, (int?)entidad, (DateTimeOffset?)host.Reloj.Now, vigenciaAntes), (fila.Estado, fila.IdEntidadDerivada, fila.FechaDerivacion, fila.VigenteHasta));
        var publico = await IncidentesHost.Data(await host.Get(null, "/api/public/incidentes"));
        var p = Assert.Single(publico.GetProperty("features").EnumerateArray()).GetProperty("properties");
        Assert.Equal("Derivado", p.GetProperty("estado").GetString());
        var derivado = p.GetProperty("derivadoA");
        Assert.Equal("Derivado a Entidad de prueba", derivado.GetProperty("etiqueta").GetString());
        Assert.Equal("https://entidad.example.org/reclamos", derivado.GetProperty("canalOficialUrl").GetString());
        Assert.Equal("Formulario de reclamos", derivado.GetProperty("canalOficialTexto").GetString());
        Assert.False(derivado.GetProperty("verificado").GetBoolean());

        // Only an existing active entity; never another derivation of a derived incident.
        var otro = await host.ReportarOk(ciudadano, BasuraAcumulada, Punto);
        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, otro, "validar")).StatusCode);
        var inexistente = await host.Accion(validador, otro, "derivar", new { idEntidad = 999 });
        Assert.Equal(HttpStatusCode.BadRequest, inexistente.StatusCode);
        Assert.Equal("La entidad no existe o no está activa.", await AlertaHost.Detail(inexistente));
        Assert.Equal(HttpStatusCode.Conflict, (await host.Accion(validador, id, "derivar", new { idEntidad = entidad })).StatusCode);
    }

    [Fact]
    public async Task A_derived_incident_expires_without_new_evidence_and_new_evidence_renews_it_V24()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var entidad = await CrearEntidad(host);
        var t0 = host.Reloj.Now;

        var sinEvidencia = await host.ReportarOk(ciudadano, BasuraAcumulada, Punto);
        var conEvidencia = await host.ReportarOk(ciudadano, BasuraAcumulada, Punto);
        foreach (var id in new[] { sinEvidencia, conEvidencia })
        {
            Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "derivar", new { idEntidad = entidad })).StatusCode);
        }

        // Six days later a new report of the same place is merged as evidence: the duration starts again.
        host.Reloj.Now = t0.AddDays(6);
        var nuevo = await host.ReportarOk(ciudadano, BasuraAcumulada, Punto);
        var fusion = await host.Accion(validador, nuevo, "fusionar", new { idIncidenteDestino = conEvidencia });
        Assert.Equal(HttpStatusCode.OK, fusion.StatusCode);
        Assert.Equal((EstadosIncidente.Fusionado, (Guid?)conEvidencia), (host.Incidentes.Get(nuevo)!.Estado, host.Incidentes.Get(nuevo)!.IdIncidenteFusion));
        var renovado = host.Incidentes.Get(conEvidencia)!;
        Assert.Equal((EstadosIncidente.Derivado, (DateTimeOffset?)t0.AddDays(6), (DateTimeOffset?)t0.AddDays(6).AddHours(168)), (renovado.Estado, renovado.UltimaEvidenciaEn, renovado.VigenteHasta));

        // At day 7 the one without evidence expires (background job); the renewed one stays public.
        host.Reloj.Now = t0.AddDays(7);
        Assert.Equal(1, await host.Servicio.ExpirarVencidosAsync());
        Assert.Equal(EstadosIncidente.Expirado, host.Incidentes.Get(sinEvidencia)!.Estado);
        Assert.Equal(t0.AddDays(7), host.Incidentes.Get(sinEvidencia)!.FechaCierre);
        Assert.Equal(EstadosIncidente.Derivado, host.Incidentes.Get(conEvidencia)!.Estado);
        var publicos = (await IncidentesHost.Data(await host.Get(null, "/api/public/incidentes"))).GetProperty("features").EnumerateArray().Select(f => f.GetProperty("id").GetGuid());
        Assert.Equal([conEvidencia], publicos);
    }

    // ---- Administración ----

    [Fact]
    public async Task Administrators_read_every_type_with_its_saved_defaults_T35()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Get(null, "/api/admin/tipos-incidente")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(validador, "/api/admin/tipos-incidente")).StatusCode);

        var antes = (await IncidentesHost.Data(await host.Get(admin, "/api/admin/tipos-incidente"))).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(Enumerable.Range(1, 15), antes.Select(t => t.GetProperty("idTipo").GetInt32()));
        Assert.Equal(
            ["idTipo", "codigo", "categoria", "nombre", "restriccionRuteo", "factorPenalizacion", "radioPenalizacionM", "vigenciaPorDefectoHoras", "vigenciaHastaResolver", "muestraAvisoSeguridad", "prioridad", "generaOrdenCuadrilla"],
            antes[0].EnumerateObject().Select(p => p.Name));
        var sumidero = antes[1];
        Assert.Equal(("SumideroTapado", "AguaDrenaje", "Penalizacion", JsonValueKind.Null, JsonValueKind.Null, 168, false),
            (sumidero.GetProperty("codigo").GetString(), sumidero.GetProperty("categoria").GetString(), sumidero.GetProperty("restriccionRuteo").GetString(),
             sumidero.GetProperty("factorPenalizacion").ValueKind, sumidero.GetProperty("radioPenalizacionM").ValueKind, sumidero.GetProperty("vigenciaPorDefectoHoras").GetInt32(), sumidero.GetProperty("vigenciaHastaResolver").GetBoolean()));
        Assert.True(antes[CalleBloqueada - 1].GetProperty("vigenciaHastaResolver").GetBoolean());

        Assert.Equal(HttpStatusCode.OK, (await host.Host.Send(HttpMethod.Put, "/api/admin/tipos-incidente/2", admin, new { factorPenalizacion = 3000, radioPenalizacionM = 150, vigenciaPorDefectoHoras = 12 })).StatusCode);
        var despues = (await IncidentesHost.Data(await host.Get(admin, "/api/admin/tipos-incidente"))).GetProperty("items")[1];
        Assert.Equal((3000, 150, 12), (despues.GetProperty("factorPenalizacion").GetInt32(), despues.GetProperty("radioPenalizacionM").GetInt32(), despues.GetProperty("vigenciaPorDefectoHoras").GetInt32()));
    }

    [Fact]
    public async Task Administrators_manage_entities_and_type_defaults_with_an_audit_line()
    {
        var logs = new CapturedLogs();
        await using var host = await IncidentesHost.StartAsync();
        host.Host.App.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>().AddProvider(logs);
        var (admin, idAdmin) = await host.ConRoles(RolesAlerta.Administrador);
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);

        Assert.Empty((await IncidentesHost.Data(await host.Get(admin, "/api/admin/entidades"))).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Get, "/api/admin/entidades", validador)).StatusCode);

        var creada = await host.Host.Send(HttpMethod.Post, "/api/admin/entidades", admin, new { nombre = "Entidad A", canalOficialUrl = "https://a.example.org", canalOficialTexto = "Web oficial" });
        Assert.Equal(HttpStatusCode.Created, creada.StatusCode);
        var entidad = await IncidentesHost.Data(creada);
        var id = entidad.GetProperty("idEntidad").GetInt32();
        Assert.False(entidad.GetProperty("verificado").GetBoolean());
        Assert.True(entidad.GetProperty("activa").GetBoolean());
        Assert.Matches($"AlertaEntidadCreada; userId=[^;]*; login=cuenta:{idAdmin}; reason=entidad:{id}", logs.Output);

        var sinFuente = await host.Host.Send(HttpMethod.Put, $"/api/admin/entidades/{id}", admin, new { nombre = "Entidad A", verificado = true });
        Assert.Equal(HttpStatusCode.BadRequest, sinFuente.StatusCode);
        Assert.Equal("Para marcar la entidad como verificada indicá la fuente oficial de verificación.", await AlertaHost.Detail(sinFuente));
        var malaUrl = await host.Host.Send(HttpMethod.Post, "/api/admin/entidades", admin, new { nombre = "Entidad B", canalOficialUrl = "javascript:alert(1)" });
        Assert.Equal(HttpStatusCode.BadRequest, malaUrl.StatusCode);
        Assert.Equal("El canal oficial debe ser una URL https:// o http:// completa.", await AlertaHost.Detail(malaUrl));
        Assert.Equal("Indicá el nombre de la entidad (hasta 150 caracteres).", await AlertaHost.Detail(await host.Host.Send(HttpMethod.Post, "/api/admin/entidades", admin, new { nombre = " " })));

        var actualizada = await host.Host.Send(HttpMethod.Put, $"/api/admin/entidades/{id}", admin, new { nombre = "Entidad A", canalOficialUrl = "https://a.example.org", verificado = true, fuenteVerificacion = "Sitio oficial consultado", activa = false });
        Assert.Equal(HttpStatusCode.OK, actualizada.StatusCode);
        Assert.Equal((true, false), (host.Incidentes.Entidades[id].Verificado, host.Incidentes.Entidades[id].Activa));
        Assert.Matches($"AlertaEntidadActualizada; userId=[^;]*; login=cuenta:{idAdmin}; reason=entidad:{id}", logs.Output);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Host.Send(HttpMethod.Put, "/api/admin/entidades/999", admin, new { nombre = "X" })).StatusCode);

        var tipo = await host.Host.Send(HttpMethod.Put, "/api/admin/tipos-incidente/3", admin, new { factorPenalizacion = 2500, radioPenalizacionM = 80, vigenciaPorDefectoHoras = 10 });
        Assert.Equal(HttpStatusCode.OK, tipo.StatusCode);
        Assert.Equal((2500, 80, 10), (host.Incidentes.Tipos[3].FactorPenalizacion, host.Incidentes.Tipos[3].RadioPenalizacionM, host.Incidentes.Tipos[3].VigenciaPorDefectoHoras));
        Assert.Matches($"AlertaTipoIncidenteActualizado; userId=[^;]*; login=cuenta:{idAdmin}; reason=tipo:3;factor:2500;radio:80;vigenciaHoras:10", logs.Output);
        var factorEnBache = await host.Host.Send(HttpMethod.Put, "/api/admin/tipos-incidente/6", admin, new { factorPenalizacion = 2000 });
        Assert.Equal(HttpStatusCode.BadRequest, factorEnBache.StatusCode);
        Assert.Equal("El factor y el radio solo se configuran en tipos que penalizan el ruteo.", await AlertaHost.Detail(factorEnBache));
        Assert.Equal("El factor de penalización va en milésimas y debe ser 1000 o más.", await AlertaHost.Detail(await host.Host.Send(HttpMethod.Put, "/api/admin/tipos-incidente/3", admin, new { factorPenalizacion = 999 })));
        Assert.Equal(HttpStatusCode.NotFound, (await host.Host.Send(HttpMethod.Put, "/api/admin/tipos-incidente/99", admin, new { vigenciaPorDefectoHoras = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Host.Send(HttpMethod.Put, "/api/admin/tipos-incidente/3", validador, new { vigenciaPorDefectoHoras = 5 })).StatusCode);
        Assert.Equal(10, host.Incidentes.Tipos[3].VigenciaPorDefectoHoras);
    }

    // ---- Eliminación de cuenta (D19, V21) ----

    [Fact]
    public async Task Deleting_the_account_anonymizes_its_incidents_and_keeps_them()
    {
        await using var host = await IncidentesHost.StartAsync();
        var (ana, idAna) = await host.Ciudadano();
        var (luis, idLuis) = await host.Ciudadano();
        var propio = await host.ReportarOk(ana, Bache, Punto);
        var ajeno = await host.ReportarOk(luis, Bache, Punto);

        Assert.Equal(HttpStatusCode.NoContent, (await host.Host.Send(HttpMethod.Delete, "/api/cuentas/yo", ana)).StatusCode);

        var anonimo = host.Incidentes.Get(propio)!;
        Assert.Null(anonimo.IdCuentaReportante);
        Assert.Equal(host.Reloj.Now, anonimo.CuentaDesvinculadaEn);
        Assert.Equal(EstadosIncidente.Pendiente, anonimo.Estado);
        Assert.Equal((idLuis, (DateTimeOffset?)null), (host.Incidentes.Get(ajeno)!.IdCuentaReportante, host.Incidentes.Get(ajeno)!.CuentaDesvinculadaEn));
        Assert.Equal(2, host.Incidentes.Filas.Count);
        Assert.DoesNotContain(host.Incidentes.Filas.Values, i => i.IdCuentaReportante == idAna);
    }

    private static async Task<int> CrearEntidad(IncidentesHost host, string nombre = "Entidad de prueba", string? url = "https://entidad.example.org", string? texto = null)
    {
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);
        var response = await host.Host.Send(HttpMethod.Post, "/api/admin/entidades", admin, new { nombre, canalOficialUrl = url, canalOficialTexto = texto });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await IncidentesHost.Data(response)).GetProperty("idEntidad").GetInt32();
    }
}
