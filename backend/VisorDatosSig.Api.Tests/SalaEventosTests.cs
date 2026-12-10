using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>In-memory dbo.EventosOperacion with the semantics of SqlEventosOperacionRepository.</summary>
internal sealed class InMemoryEventosOperacion : IEventosOperacionRepository
{
    private readonly object sync = new();
    private long next = 1;
    public List<(EventoOperacionGuardado Evento, IReadOnlyList<string> Roles, Guid? Cuenta)> Filas { get; } = new();
    public Exception? Falla { get; set; }

    public Task InsertarAsync(NuevoEventoOperacion evento, CancellationToken cancellationToken)
    {
        if (Falla is not null) throw Falla;
        lock (sync) Filas.Add((new EventoOperacionGuardado(next++, evento.OcurridoEn, evento.Tipo, evento.Datos), evento.Roles, evento.IdCuenta));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<EventoOperacionGuardado>> ListarAsync(DateTimeOffset desde, int maximo, IReadOnlyCollection<string> roles, Guid idCuenta, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult<IReadOnlyList<EventoOperacionGuardado>>(Filas
                .Where(f => f.Evento.OcurridoEn >= desde && AudienciaEvento.Visible(f.Roles, f.Cuenta, roles, idCuenta))
                .Select(f => f.Evento)
                .OrderByDescending(e => e.OcurridoEn).ThenByDescending(e => e.Id).Take(maximo).ToList());
    }

    public Task<int> BorrarAnterioresAsync(DateTimeOffset antes, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult(Filas.RemoveAll(f => f.Evento.OcurridoEn < antes));
    }

    public void Agregar(DateTimeOffset cuando, string tipo, string datos, IReadOnlyList<string> roles, Guid? cuenta = null) =>
        InsertarAsync(new NuevoEventoOperacion(cuando, tipo, datos, roles, cuenta), CancellationToken.None);
}

/// <summary>S30 C5: every hub publication is stored in dbo.EventosOperacion and <c>GET /api/sala/eventos</c> serves the last 6 h.</summary>
public sealed class SalaEventosTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-10T16:00:00Z");

    // ---- Options, window and audience (no host) ----

    [Theory]
    [InlineData(null, 48)]
    [InlineData("72", 72)]
    [InlineData("6", 6)]
    [InlineData("5", 48)]
    [InlineData("0", 48)]
    [InlineData("x", 48)]
    [InlineData("8761", 48)]
    public void Retention_is_48_hours_by_default_and_from_6_to_8760(string? valor, int horas)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Sala:RetencionEventosHoras"] = valor }).Build();
        var options = SalaOptions.From(configuration);
        Assert.Equal(horas, options.RetencionEventosHoras);
        Assert.Equal(T0.AddHours(-horas), options.CorteRetencion(T0));
    }

    [Fact]
    public void The_feed_window_defaults_to_and_never_exceeds_the_last_6_hours()
    {
        Assert.Equal((true, T0.AddHours(-6)), VentanaSala.DesdeEventos(null, T0));
        Assert.Equal((true, T0.AddHours(-6)), VentanaSala.DesdeEventos("2026-12-09T00:00:00Z", T0));
        Assert.Equal((true, T0.AddHours(-1)), VentanaSala.DesdeEventos("2026-12-10T11:00:00-04:00", T0));
        Assert.False(VentanaSala.DesdeEventos("ayer", T0).Ok);
    }

    [Fact]
    public void A_reader_sees_events_for_one_of_its_roles_and_account_events_only_when_they_are_its_own()
    {
        var yo = Guid.NewGuid();
        Assert.True(AudienciaEvento.Visible(EventosOperacion.Equipo, null, [RolesAlerta.Validador], yo));
        Assert.True(AudienciaEvento.Visible(EventosOperacion.Revisores, null, [RolesAlerta.Administrador], yo));
        Assert.False(AudienciaEvento.Visible(EventosOperacion.Cuadrillas, null, [RolesAlerta.Validador, RolesAlerta.Administrador], yo));
        Assert.False(AudienciaEvento.Visible(EventosOperacion.Cuadrillas, Guid.NewGuid(), [RolesAlerta.Validador, RolesAlerta.Cuadrilla], yo));
        Assert.True(AudienciaEvento.Visible(EventosOperacion.Cuadrillas, yo, [RolesAlerta.Validador, RolesAlerta.Cuadrilla], yo));
        Assert.Equal(",Validador,Administrador,", AudienciaEvento.Codificar(EventosOperacion.Revisores));
        Assert.Equal(["Validador", "Administrador"], AudienciaEvento.Decodificar(",Validador,Administrador,"));
    }

    // ---- Persistence at the publication point ----

    private static async Task<(IncidentesHost Host, InMemoryEventosOperacion Eventos)> StartAsync(IReadOnlyDictionary<string, string?>? settings = null)
    {
        var eventos = new InMemoryEventosOperacion();
        var host = await IncidentesHost.StartAsync(settings: settings, extra: (s, c) =>
        {
            s.AddSingleton<IEventosOperacionRepository>(eventos);
            s.AddSingleton<ILineaTiempoRepository>(new InMemoryLineaTiempo());
            s.AddSingleton<ILluviaHorariaRepository>(new InMemoryLluviaHoraria());
            s.AddAlertaSala(c);
        }, extraMap: app => app.MapAlertaSala());
        return (host, eventos);
    }

    [Fact]
    public async Task Every_hub_publication_is_stored_with_the_same_payload_the_hub_sent()
    {
        var (host, eventos) = await StartAsync();
        await using var _ = host;
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var (hub, _) = await HubTestClient.ConnectAsync(host.BaseAddress, validador);
        await using var __ = hub!;

        var id = await host.ReportarOk(ciudadano, 1, IncidentesHost.SobreTramo60);
        var enviado = await hub!.EsperarAsync(EventosOperacion.IncidenteReportado);

        var (evento, roles, cuenta) = Assert.Single(eventos.Filas);
        Assert.Equal((EventosOperacion.IncidenteReportado, host.Reloj.Now, (Guid?)null), (evento.Tipo, evento.OcurridoEn, cuenta));
        Assert.Equal(EventosOperacion.Revisores, roles);
        Assert.True(JsonElement.DeepEquals(enviado, JsonDocument.Parse(evento.Datos).RootElement));
        Assert.Equal(id.ToString(), JsonDocument.Parse(evento.Datos).RootElement.GetProperty("incidente").GetProperty("id").GetString());

        Assert.Equal(HttpStatusCode.OK, (await host.Accion(validador, id, "validar")).StatusCode);
        Assert.Equal(
            [EventosOperacion.IncidenteReportado, EventosOperacion.IncidenteEstadoCambiado, EventosOperacion.IncidenteValidado, EventosOperacion.RestriccionActivada],
            eventos.Filas.Select(f => f.Evento.Tipo));
    }

    [Fact]
    public async Task A_storage_failure_is_logged_and_neither_the_action_nor_the_hub_fails()
    {
        var (host, eventos) = await StartAsync();
        await using var _ = host;
        eventos.Falla = new InvalidOperationException("sin base");
        var (ciudadano, _) = await host.Ciudadano();
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var (hub, _) = await HubTestClient.ConnectAsync(host.BaseAddress, validador);
        await using var __ = hub!;

        var id = await host.ReportarOk(ciudadano, 1, IncidentesHost.SobreTramo60);

        await hub!.EsperarAsync(EventosOperacion.IncidenteReportado);
        Assert.Equal(EstadosIncidente.Pendiente, host.Incidentes.Get(id)!.Estado);
        Assert.Empty(eventos.Filas);
    }

    [Fact]
    public async Task Crew_position_events_are_never_stored()
    {
        var (host, eventos) = await StartAsync();
        await using var _ = host;
        var publicador = host.Host.App.Services.GetRequiredService<IOperacionEventos>();

        await publicador.PublicarAsync("PosicionCuadrillaActualizada", new { idCuenta = Guid.NewGuid(), lat = -17.78, lon = -63.18 }, EventosOperacion.Revisores);
        await publicador.PublicarACuentaAsync(EventosOperacion.OrdenCuadrillaAsignada, new { idOrden = 1 }, Guid.NewGuid(), EventosOperacion.Cuadrillas);

        var (evento, roles, cuenta) = Assert.Single(eventos.Filas);
        Assert.Equal(EventosOperacion.OrdenCuadrillaAsignada, evento.Tipo);
        Assert.Equal(EventosOperacion.Cuadrillas, roles);
        Assert.NotNull(cuenta);
        Assert.Contains("PosicionCuadrillaActualizada", SignalROperacionEventos.NoSeGuardan);
    }

    // ---- GET /api/sala/eventos ----

    [Fact]
    public async Task The_feed_returns_the_last_6_hours_newest_first_with_the_stored_payload()
    {
        var (host, eventos) = await StartAsync();
        await using var _ = host;
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var ahora = host.Reloj.Now;
        eventos.Agregar(ahora.AddHours(-7), EventosOperacion.IncidenteReportado, """{"viejo":true}""", EventosOperacion.Revisores);
        eventos.Agregar(ahora.AddHours(-2), EventosOperacion.IncidenteValidado, """{"incidente":{"id":"x"}}""", EventosOperacion.Equipo);
        eventos.Agregar(ahora.AddMinutes(-1), EventosOperacion.RestriccionActivada, """{"idIncidente":"x","restricciones":[]}""", EventosOperacion.Equipo);
        eventos.Agregar(ahora.AddMinutes(-1), EventosOperacion.OrdenCuadrillaAsignada, """{"idOrden":3}""", EventosOperacion.Cuadrillas, Guid.NewGuid());

        var response = await host.Get(validador, "/api/sala/eventos");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await IncidentesHost.Data(response)).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal([EventosOperacion.RestriccionActivada, EventosOperacion.IncidenteValidado], items.Select(i => i.GetProperty("tipo").GetString()));
        Assert.Equal(ahora.AddMinutes(-1), items[0].GetProperty("ocurridoEn").GetDateTimeOffset());
        Assert.Equal("x", items[0].GetProperty("datos").GetProperty("idIncidente").GetString());
        Assert.True(items[0].GetProperty("id").GetInt64() > items[1].GetProperty("id").GetInt64());

        var desde = Uri.EscapeDataString(ahora.AddMinutes(-30).ToString("O"));
        var recientes = (await IncidentesHost.Data(await host.Get(validador, $"/api/sala/eventos?desde={desde}"))).GetProperty("items");
        Assert.Equal(1, recientes.GetArrayLength());
    }

    [Fact]
    public async Task The_feed_has_at_most_200_events()
    {
        var (host, eventos) = await StartAsync();
        await using var _ = host;
        var (admin, _) = await host.ConRoles(RolesAlerta.Administrador);
        for (var i = 0; i < 250; i++) eventos.Agregar(host.Reloj.Now.AddSeconds(-i), EventosOperacion.IncidenteEstadoCambiado, "{}", EventosOperacion.Equipo);

        var items = (await IncidentesHost.Data(await host.Get(admin, "/api/sala/eventos"))).GetProperty("items");

        Assert.Equal(200, items.GetArrayLength());
        Assert.Equal(host.Reloj.Now, items[0].GetProperty("ocurridoEn").GetDateTimeOffset());
    }

    [Fact]
    public async Task An_invalid_desde_is_400_and_only_validators_and_administrators_read_the_feed()
    {
        var (host, _) = await StartAsync();
        await using var _h = host;
        var (validador, _) = await host.ConRoles(RolesAlerta.Validador);
        var (ciudadano, _) = await host.Ciudadano();
        var (cuadrilla, _) = await host.ConRoles(RolesAlerta.Cuadrilla);

        var invalido = await host.Get(validador, "/api/sala/eventos?desde=ayer");
        Assert.Equal(HttpStatusCode.BadRequest, invalido.StatusCode);
        Assert.Equal("desde debe ser una fecha ISO 8601 con zona, por ejemplo 2026-12-10T12:00:00-04:00.", await AlertaHost.Detail(invalido));
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Get(null, "/api/sala/eventos")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(ciudadano, "/api/sala/eventos")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Get(cuadrilla, "/api/sala/eventos")).StatusCode);
    }

    // ---- Retention ----

    [Fact]
    public async Task The_purge_deletes_the_events_older_than_the_retention()
    {
        var (host, eventos) = await StartAsync(new Dictionary<string, string?> { ["Sala:RetencionEventosHoras"] = "24" });
        await using var _ = host;
        var ahora = host.Reloj.Now;
        eventos.Agregar(ahora.AddHours(-25), EventosOperacion.IncidenteReportado, "{}", EventosOperacion.Revisores);
        eventos.Agregar(ahora.AddHours(-23), EventosOperacion.IncidenteReportado, "{}", EventosOperacion.Revisores);

        var borrados = await host.Host.App.Services.GetRequiredService<RetencionEventosOperacion>().PurgarAsync(CancellationToken.None);

        Assert.Equal(1, borrados);
        Assert.Equal(ahora.AddHours(-23), Assert.Single(eventos.Filas).Evento.OcurridoEn);
    }
}
