using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// In-memory dbo.OrdenesCuadrilla / dbo.EjecucionesCuadrilla with the semantics of SqlCuadrillaRepository: the execution,
/// the order, the incident and its restrictions change under one lock (the SQL transaction).
/// </summary>
internal sealed class InMemoryCuadrillas(InMemoryIncidentes incidentes, InMemoryRestricciones restricciones, InMemoryCuentas cuentas) : ICuadrillaRepository
{
    private readonly object sync = new();
    public Dictionary<Guid, OrdenCuadrilla> Ordenes { get; } = new();
    public List<EjecucionCuadrilla> Ejecuciones { get; } = new();

    public OrdenCuadrilla? Orden(Guid id) { lock (sync) return Ordenes.GetValueOrDefault(id); }
    public EjecucionCuadrilla[] EjecucionesSnapshot() { lock (sync) return Ejecuciones.ToArray(); }

    public Task<OrdenCuadrilla?> InsertarOrdenAsync(OrdenCuadrilla orden, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (orden.IdIncidente is { } inc && Ordenes.Values.FirstOrDefault(o => o.IdIncidente == inc && o.Abierta) is { } abierta)
                return Task.FromResult<OrdenCuadrilla?>(abierta);
            Ordenes.Add(orden.IdOrden, orden);
            return Task.FromResult<OrdenCuadrilla?>(null);
        }
    }

    public Task<OrdenCuadrilla?> ObtenerOrdenAsync(Guid idOrden, CancellationToken cancellationToken) => Task.FromResult(Orden(idOrden));

    public Task<PaginaOrdenes> ListarOrdenesAsync(FiltroOrdenes f, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var all = Ordenes.Values
                .Where(o => f.Estados.Count == 0 || f.Estados.Contains(o.Estado))
                .Where(o => f.IdCuenta is null || o.IdCuenta == f.IdCuenta)
                .Where(o => f.Desde is null || o.FechaAsignacion >= f.Desde)
                .Where(o => f.Hasta is null || o.FechaAsignacion < f.Hasta)
                .OrderByDescending(o => o.FechaAsignacion).ThenBy(o => o.IdOrden).ToList();
            return Task.FromResult(new PaginaOrdenes(all.Skip((f.Page - 1) * f.PageSize).Take(f.PageSize).ToList(), all.Count, f.Page, f.PageSize));
        }
    }

    public Task<IReadOnlyList<CuadrillaDisponible>> ListarCuadrillasAsync(CancellationToken cancellationToken)
    {
        // Same join as the SQL: dbo.Cuentas (Activa) with dbo.CuentaRoles (Cuadrilla), open orders counted per account.
        var activas = cuentas.Cuentas.Values.ToArray()
            .Where(c => c.Estado == EstadosCuenta.Activa && c.Roles.Contains(RolesAlerta.Cuadrilla))
            .OrderBy(c => c.Nombre, StringComparer.Ordinal).ThenBy(c => c.Id);
        lock (sync)
            return Task.FromResult<IReadOnlyList<CuadrillaDisponible>>(activas
                .Select(c => new CuadrillaDisponible(c.Id, c.Nombre, Ordenes.Values.Count(o => o.IdCuenta == c.Id && o.Abierta), c.CodigoCuadrilla)).ToList());
    }

    public Task<IReadOnlyList<OrdenCuadrilla>> ListarDeCuentaAsync(Guid idCuenta, IReadOnlyCollection<string> estados, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult<IReadOnlyList<OrdenCuadrilla>>(Ordenes.Values
                .Where(o => o.IdCuenta == idCuenta && (estados.Count == 0 || estados.Contains(o.Estado)))
                .OrderByDescending(o => o.FechaAsignacion).ThenBy(o => o.IdOrden).ToList());
    }

    public Task<bool> ActualizarOrdenAsync(OrdenCuadrilla orden, string estadoEsperado, Guid? cuentaEsperada, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (!Ordenes.TryGetValue(orden.IdOrden, out var actual) || actual.Estado != estadoEsperado || actual.IdCuenta != cuentaEsperada) return Task.FromResult(false);
            Ordenes[orden.IdOrden] = actual with
            {
                Estado = orden.Estado,
                IdCuenta = orden.IdCuenta,
                FechaAsignacion = orden.FechaAsignacion,
                FechaCierre = orden.FechaCierre,
                Prioridad = orden.Prioridad
            };
            return Task.FromResult(true);
        }
    }

    public Task<IReadOnlyList<EjecucionCuadrilla>> ListarEjecucionesAsync(Guid idOrden, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult<IReadOnlyList<EjecucionCuadrilla>>(Ejecuciones.Where(e => e.IdOrden == idOrden).OrderBy(e => e.FechaRecepcion).ToList());
    }

    public Task<EjecucionCuadrilla?> ObtenerEjecucionAsync(Guid idEjecucion, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult(Ejecuciones.FirstOrDefault(e => e.IdEjecucion == idEjecucion));
    }

    public async Task<RegistroEjecucion> RegistrarEjecucionAsync(EjecucionCuadrilla e, string estadoOrden, CierreIncidente? cierre, CancellationToken cancellationToken)
    {
        // Simulates the SQL lock wait so concurrent requests really overlap.
        await Task.Yield();
        lock (sync)
        {
            if (Ejecuciones.FirstOrDefault(x => x.IdCuenta == e.IdCuenta && x.ClaveIdempotencia == e.ClaveIdempotencia) is { } previa)
                return new RegistroEjecucion(ResultadoRegistroEjecucion.Repetida, previa, Ordenes.GetValueOrDefault(previa.IdOrden));
            if (!Ordenes.TryGetValue(e.IdOrden, out var orden) || orden.IdCuenta != e.IdCuenta) return new RegistroEjecucion(ResultadoRegistroEjecucion.NoEncontrada, null, null);
            if (!orden.Abierta) return new RegistroEjecucion(ResultadoRegistroEjecucion.Cerrada, null, orden);
            Ejecuciones.Add(e);
            var final = estadoOrden is EstadosOrden.Completada or EstadosOrden.Cancelada;
            orden = orden with { Estado = estadoOrden, UltimoResultado = e.Resultado, FechaCierre = final ? e.FechaRecepcion : null };
            Ordenes[orden.IdOrden] = orden;
            string? anterior = null;
            var levantadas = new List<long>();
            if (cierre is not null && orden.IdIncidente is { } idIncidente && incidentes.Get(idIncidente) is { } incidente && cierre.EstadosOrigen.Contains(incidente.Estado))
            {
                if (!incidentes.ActualizarAsync(incidente with { Estado = cierre.EstadoDestino, FechaCierre = e.FechaRecepcion }, incidente.Estado, cancellationToken).Result)
                    throw new InvalidOperationException("incident changed inside the lock");
                anterior = incidente.Estado;
                foreach (var r in restricciones.ListarDeIncidenteAsync(idIncidente, cancellationToken).Result)
                    if (r.Activa && restricciones.ExpirarAsync(r.IdRestriccion, e.FechaRecepcion, cancellationToken).Result) levantadas.Add(r.IdRestriccion);
            }
            return new RegistroEjecucion(ResultadoRegistroEjecucion.Creada, e, orden, anterior, levantadas);
        }
    }

    public Task<IReadOnlyList<FotoVencida>> ListarFotosVencidasAsync(DateTimeOffset limite, int maximo, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult<IReadOnlyList<FotoVencida>>(Ejecuciones
                .Where(e => e.FotoClave is not null && e.FotoEliminadaEn is null && e.FechaRecepcion <= limite)
                .OrderBy(e => e.FechaRecepcion).Take(maximo).Select(e => new FotoVencida(e.IdEjecucion, e.FotoClave!)).ToList());
    }

    public Task<bool> MarcarFotoEliminadaAsync(Guid idEjecucion, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var i = Ejecuciones.FindIndex(e => e.IdEjecucion == idEjecucion && e.FotoEliminadaEn is null);
            if (i < 0) return Task.FromResult(false);
            Ejecuciones[i] = Ejecuciones[i] with { FotoEliminadaEn = ahora };
            return Task.FromResult(true);
        }
    }

    public Task DesvincularCuentaAsync(Guid idCuenta, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            foreach (var orden in Ordenes.Values.Where(o => o.IdCuenta == idCuenta).ToList())
                Ordenes[orden.IdOrden] = orden with
                {
                    IdCuenta = null,
                    CuentaDesvinculadaEn = ahora,
                    Estado = orden.Abierta ? EstadosOrden.Cancelada : orden.Estado,
                    FechaCierre = orden.Abierta ? ahora : orden.FechaCierre
                };
            for (var i = 0; i < Ejecuciones.Count; i++)
                if (Ejecuciones[i].IdCuenta == idCuenta) Ejecuciones[i] = Ejecuciones[i] with { IdCuenta = null, CuentaDesvinculadaEn = ahora };
        }
        return Task.CompletedTask;
    }
}

/// <summary>
/// In-memory dbo.PosicionesCuadrilla with the semantics of SqlPosicionCuadrillaRepository: the 5 s throttle is checked and
/// the point stored under one lock (the SQL UPDLOCK, HOLDLOCK); the crews on shift join the accounts like the SQL.
/// </summary>
internal sealed class InMemoryPosiciones(InMemoryCuentas cuentas) : IPosicionCuadrillaRepository
{
    private readonly object sync = new();
    private readonly List<PosicionCuadrilla> posiciones = new();

    public PosicionCuadrilla[] Snapshot() { lock (sync) return posiciones.ToArray(); }
    public void Agregar(PosicionCuadrilla posicion) { lock (sync) posiciones.Add(posicion); }

    public Task<bool> RegistrarAsync(PosicionCuadrilla posicion, TimeSpan intervaloMinimo, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (posicion.Turno == TurnosCuadrilla.Activo &&
                posiciones.Any(p => p.IdCuenta == posicion.IdCuenta && p.FechaRecepcion > posicion.FechaRecepcion - intervaloMinimo))
                return Task.FromResult(false);
            posiciones.Add(posicion);
            return Task.FromResult(true);
        }
    }

    public Task<IReadOnlyList<UltimaPosicionCuadrilla>> ListarEnTurnoAsync(DateTimeOffset desde, Guid? idCuenta, CancellationToken cancellationToken)
    {
        var activas = cuentas.Cuentas.Values.ToArray()
            .Where(c => c.Estado == EstadosCuenta.Activa && c.Roles.Contains(RolesAlerta.Cuadrilla) && (idCuenta is null || c.Id == idCuenta))
            .OrderBy(c => c.Nombre, StringComparer.Ordinal).ThenBy(c => c.Id);
        lock (sync)
        {
            var items = new List<UltimaPosicionCuadrilla>();
            foreach (var cuenta in activas)
            {
                // Last point by reception time; on a tie the one stored last (the SQL breaks ties by IdPosicion).
                var ultima = posiciones.Select((p, i) => (p, i)).Where(x => x.p.IdCuenta == cuenta.Id)
                    .OrderByDescending(x => x.p.FechaRecepcion).ThenByDescending(x => x.i).Select(x => x.p).FirstOrDefault();
                if (ultima is null || ultima.Turno != TurnosCuadrilla.Activo || ultima.FechaRecepcion < desde) continue;
                items.Add(new UltimaPosicionCuadrilla(cuenta.Id, cuenta.Nombre, ultima.Lat, ultima.Lon, ultima.FechaRecepcion, ultima.EjecucionesEnCola, cuenta.CodigoCuadrilla));
            }
            return Task.FromResult<IReadOnlyList<UltimaPosicionCuadrilla>>(items);
        }
    }

    public Task<int> PurgarAsync(DateTimeOffset limite, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult(posiciones.RemoveAll(p => p.FechaRecepcion < limite));
    }

    public Task BorrarDeCuentaAsync(Guid idCuenta, CancellationToken cancellationToken)
    {
        lock (sync) posiciones.RemoveAll(p => p.IdCuenta == idCuenta);
        return Task.CompletedTask;
    }
}

/// <summary>Incidents (with the dos_caminos graph), Etapa 8 notifications and the crew module over in-memory storage.</summary>
internal sealed class CuadrillasHost : IAsyncDisposable
{
    public const int SumideroTapado = 2;
    public const int CanalDesbordado = 3;
    public const int CalleAnegada = 1;
    public const int FugaAgua = 4;
    public const int Bache = 6;

    public required NotificacionesHost Notificaciones { get; init; }
    public required InMemoryCuadrillas Datos { get; init; }
    public required InMemoryPosiciones Posiciones { get; init; }
    public IncidentesHost Incidentes => Notificaciones.Incidentes;
    public AlertaHost Host => Notificaciones.Host;
    public ManualTime Reloj => Incidentes.Reloj;

    public static async Task<CuadrillasHost> StartAsync(string? grafo = "dos_caminos", Action<IServiceCollection>? services = null, Action<Microsoft.AspNetCore.Builder.WebApplication>? extraMap = null, IReadOnlyDictionary<string, string?>? settings = null)
    {
        var n = await NotificacionesHost.StartAsync(settings: settings, grafo: grafo, services: s =>
        {
            services?.Invoke(s);
            s.AddSingleton(sp => new InMemoryCuadrillas((InMemoryIncidentes)sp.GetRequiredService<IIncidenteRepository>(), (InMemoryRestricciones)sp.GetRequiredService<IRestriccionRepository>(),
                (InMemoryCuentas)sp.GetRequiredService<ICuentaRepository>()));
            s.AddSingleton<ICuadrillaRepository>(sp => sp.GetRequiredService<InMemoryCuadrillas>());
            s.AddSingleton(sp => new InMemoryPosiciones((InMemoryCuentas)sp.GetRequiredService<ICuentaRepository>()));
            s.AddSingleton<IPosicionCuadrillaRepository>(sp => sp.GetRequiredService<InMemoryPosiciones>());
            s.AddAlertaCuadrillas();
        }, extraMap: app =>
        {
            app.MapAlertaCuadrillas();
            extraMap?.Invoke(app);
        });
        var host = new CuadrillasHost
        {
            Notificaciones = n,
            Datos = n.Host.App.Services.GetRequiredService<InMemoryCuadrillas>(),
            Posiciones = n.Host.App.Services.GetRequiredService<InMemoryPosiciones>()
        };
        if (grafo is not null)
        {
            await host.Incidentes.ConfigurarPenalizacion(SumideroTapado, 1500, 30);
            await host.Incidentes.ConfigurarPenalizacion(CanalDesbordado, 2000, 30);
        }
        return host;
    }

    public ValueTask DisposeAsync() => Notificaciones.DisposeAsync();

    private string? validador;

    public async Task<string> Validador() => validador ??= (await Incidentes.ConRoles(RolesAlerta.Validador)).Token;

    /// <summary>A citizen report on segment 60, validated by a validator; returns its id.</summary>
    public async Task<Guid> IncidenteValidado(int idTipo = SumideroTapado, bool validar = true)
    {
        var (ciudadano, _) = await Incidentes.Ciudadano();
        var id = await Incidentes.ReportarOk(ciudadano, idTipo, IncidentesHost.SobreTramo60, "Agua acumulada");
        if (validar)
        {
            var response = await Incidentes.Accion(await Validador(), id, "validar");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        return id;
    }

    public Task<(string Token, Guid Id)> Cuadrilla() => Incidentes.ConRoles(RolesAlerta.Cuadrilla);

    /// <summary>
    /// Connects to <c>/hubs/operacion</c> and waits until the server registered the connection (OnConnectedAsync runs after
    /// the handshake answer, so an event published right after the handshake could otherwise miss it).
    /// </summary>
    public async Task<HubTestClient> Hub(string token)
    {
        var conexiones = Host.App.Services.GetRequiredService<OperacionConexiones>();
        var antes = conexiones.De(EventosOperacion.Equipo).Count;
        var (cliente, status) = await HubTestClient.ConnectAsync(Incidentes.BaseAddress, token);
        Assert.Equal(HttpStatusCode.SwitchingProtocols, status);
        var limite = DateTime.UtcNow.AddSeconds(5);
        while (conexiones.De(EventosOperacion.Equipo).Count <= antes)
        {
            if (DateTime.UtcNow > limite) throw new TimeoutException("El hub no registró la conexión.");
            await Task.Delay(10);
        }
        return cliente!;
    }

    public Task<HttpResponseMessage> Crear(string? bearer, Guid? idIncidente, Guid? idCuenta, string? prioridad = "Alta", string? tipo = null, string? indicaciones = null) =>
        Host.Send(HttpMethod.Post, "/api/cuadrillas/ordenes", bearer, new { idIncidente, idCuenta, prioridad, tipo, indicaciones });

    public async Task<Guid> CrearOk(Guid idIncidente, Guid idCuenta, string prioridad = "Alta")
    {
        var response = await Crear(await Validador(), idIncidente, idCuenta, prioridad);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await IncidentesHost.Data(response)).GetProperty("id").GetGuid();
    }

    /// <summary>The usual execution request (multipart). Pass <paramref name="clave"/> null to omit the header.</summary>
    public Task<HttpResponseMessage> Ejecutar(string bearer, Guid idOrden, string? clave, string? resultado = "Resuelto", string? observacion = "Sumidero destapado",
        (double Lat, double Lon)? gps = null, string? fechaDispositivo = "2026-12-09T10:15:00-04:00", byte[]? foto = null, bool sinGps = false)
    {
        var form = new MultipartFormDataContent();
        if (resultado is not null) form.Add(new StringContent(resultado), "resultado");
        if (observacion is not null) form.Add(new StringContent(observacion), "observacion");
        var punto = gps ?? IncidentesHost.SobreTramo60;
        if (!sinGps)
        {
            form.Add(new StringContent(punto.Lat.ToString(CultureInfo.InvariantCulture)), "lat");
            form.Add(new StringContent(punto.Lon.ToString(CultureInfo.InvariantCulture)), "lon");
        }
        if (fechaDispositivo is not null) form.Add(new StringContent(fechaDispositivo), "fechaDispositivo");
        if (foto is not null) form.Add(new ByteArrayContent(foto) { Headers = { ContentType = new MediaTypeHeaderValue("image/jpeg") } }, "foto", "foto.jpg");
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/cuadrillas/ordenes/{idOrden}/ejecutar") { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (clave is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", clave);
        return Host.Client.SendAsync(request);
    }

    public static string Replayed(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Idempotent-Replayed", out var values) ? string.Join(",", values) : "";

    public static Task<JsonElement> Data(HttpResponseMessage response) => IncidentesHost.Data(response);
}
