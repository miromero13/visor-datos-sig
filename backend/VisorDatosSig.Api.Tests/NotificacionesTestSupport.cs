using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>
/// A square grid standing in for H3 in the tests: cells of 0.003° (≈ 330 m) packed as (latIndex &lt;&lt; 32) | lonIndex.
/// Records every call so the tests can check the resolution.
/// </summary>
internal sealed class GridH3 : IH3Indexer
{
    public const double Tamano = 0.003;
    public ConcurrentQueue<(double Lat, double Lon, byte Resolution)> Calls { get; } = new();

    public ulong? Cell(double lat, double lon, byte resolution)
    {
        Calls.Enqueue((lat, lon, resolution));
        return Celda(lat, lon);
    }

    public static ulong Celda(double lat, double lon) =>
        ((ulong)Math.Floor((lat + 90) / Tamano) << 32) | (ulong)Math.Floor((lon + 180) / Tamano);
}

/// <summary>"k rings" on <see cref="GridH3"/>: the (2k+1)² square around the cell. Records the requested k.</summary>
internal sealed class GridVecindad : IH3Vecindad
{
    public ConcurrentQueue<(ulong Cell, int K)> Calls { get; } = new();

    public IReadOnlySet<ulong> Disk(ulong cell, int k)
    {
        Calls.Enqueue((cell, k));
        var (lat, lon) = ((long)(cell >> 32), (long)(cell & 0xFFFFFFFF));
        var result = new HashSet<ulong>();
        for (var i = -k; i <= k; i++)
            for (var j = -k; j <= k; j++)
                result.Add(((ulong)(lat + i) << 32) | (ulong)(lon + j));
        return result;
    }
}

/// <summary>In-memory LugaresGuardados / DispositivosPush / NotificacionesEnviadas with the semantics of the SQL repositories.</summary>
internal sealed class InMemoryNotificaciones(InMemoryCuentas cuentas) : ILugarRepository, IDispositivoPushRepository, INotificacionRepository
{
    private readonly object sync = new();
    private long nextNotificacion = 1;
    public List<LugarGuardado> Lugares { get; } = new();
    public List<DispositivoPush> Dispositivos { get; } = new();
    public List<(long Id, string Tipo, Guid IdCuenta, Guid IdIncidente, DateTimeOffset Fecha, string Resultado)> Enviadas { get; } = new();

    public LugarGuardado[] LugaresDe(Guid cuenta) { lock (sync) return Lugares.Where(l => l.IdCuenta == cuenta).ToArray(); }
    public DispositivoPush[] DispositivosSnapshot() { lock (sync) return Dispositivos.ToArray(); }
    public (long Id, string Tipo, Guid IdCuenta, Guid IdIncidente, DateTimeOffset Fecha, string Resultado)[] EnviadasSnapshot() { lock (sync) return Enviadas.ToArray(); }

    private bool Activa(Guid cuenta) => cuentas.Cuentas.TryGetValue(cuenta, out var c) && c.Estado == EstadosCuenta.Activa;

    public Task<IReadOnlyList<LugarGuardado>> ListarDeCuentaAsync(Guid idCuenta, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult<IReadOnlyList<LugarGuardado>>(Lugares.Where(l => l.IdCuenta == idCuenta).OrderBy(l => l.FechaAlta).ToList());
    }

    public Task<bool> AgregarAsync(LugarGuardado lugar, int maximo, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (Lugares.Count(l => l.IdCuenta == lugar.IdCuenta) >= maximo) return Task.FromResult(false);
            Lugares.Add(lugar);
            return Task.FromResult(true);
        }
    }

    public Task<bool> EliminarAsync(Guid idCuenta, Guid idLugar, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult(Lugares.RemoveAll(l => l.IdCuenta == idCuenta && l.IdLugar == idLugar) > 0);
    }

    public Task<LugarGuardado?> ActualizarAsync(Guid idCuenta, Guid idLugar, string? nombre, bool? recibirAvisos, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var i = Lugares.FindIndex(l => l.IdCuenta == idCuenta && l.IdLugar == idLugar);
            if (i < 0) return Task.FromResult<LugarGuardado?>(null);
            Lugares[i] = Lugares[i] with { Nombre = nombre ?? Lugares[i].Nombre, RecibirAvisos = recibirAvisos ?? Lugares[i].RecibirAvisos };
            return Task.FromResult<LugarGuardado?>(Lugares[i]);
        }
    }

    public Task<IReadOnlyList<Guid>> ListarCuentasConAvisosEnCeldasAsync(IReadOnlyCollection<long> celdas, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult<IReadOnlyList<Guid>>(Lugares.Where(l => l.RecibirAvisos && celdas.Contains(l.CeldaH3) && Activa(l.IdCuenta)).Select(l => l.IdCuenta).Distinct().ToList());
    }

    public Task<(DispositivoPush Dispositivo, bool Creado)> RegistrarAsync(Guid idCuenta, string token, string plataforma, bool avisosPendientes, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var i = Dispositivos.FindIndex(d => d.TokenFcm == token);
            if (i < 0)
            {
                var nuevo = new DispositivoPush(Guid.NewGuid(), idCuenta, token, plataforma, ahora, ahora, true, avisosPendientes);
                Dispositivos.Add(nuevo);
                return Task.FromResult((nuevo, true));
            }
            var movido = Dispositivos[i] with { IdCuenta = idCuenta, Plataforma = plataforma, AvisosPendientes = avisosPendientes, Activo = true, UltimoUso = ahora };
            Dispositivos[i] = movido;
            return Task.FromResult((movido, false));
        }
    }

    Task<bool> IDispositivoPushRepository.EliminarAsync(Guid idCuenta, Guid idDispositivo, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult(Dispositivos.RemoveAll(d => d.IdCuenta == idCuenta && d.IdDispositivo == idDispositivo) > 0);
    }

    public Task<bool> DesactivarDeCuentaAsync(Guid idCuenta, Guid idDispositivo, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var i = Dispositivos.FindIndex(d => d.IdCuenta == idCuenta && d.IdDispositivo == idDispositivo);
            if (i < 0) return Task.FromResult(false);
            Dispositivos[i] = Dispositivos[i] with { Activo = false };
            return Task.FromResult(true);
        }
    }

    public Task<IReadOnlyList<DispositivoPush>> ListarActivosDeCuentasAsync(IReadOnlyCollection<Guid> cuentasPedidas, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult<IReadOnlyList<DispositivoPush>>(Dispositivos.Where(d => d.Activo && Activa(d.IdCuenta) && cuentasPedidas.Contains(d.IdCuenta)).ToList());
    }

    /// <summary>When set, the next validator listing throws it once (a storage failure in the middle of a send).</summary>
    public Exception? FallaUnaVezAlListarValidadores { get => falla; set => falla = value; }
    private Exception? falla;

    public Task<IReadOnlyList<DispositivoPush>> ListarActivosDeValidadoresAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref falla, null) is { } error) throw error;
        lock (sync)
            return Task.FromResult<IReadOnlyList<DispositivoPush>>(Dispositivos
                .Where(d => d.Activo && d.AvisosPendientes && Activa(d.IdCuenta) && cuentas.Cuentas[d.IdCuenta].Roles.Contains(RolesAlerta.Validador)).ToList());
    }

    public Task DesactivarAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        lock (sync)
            for (var i = 0; i < Dispositivos.Count; i++)
                if (ids.Contains(Dispositivos[i].IdDispositivo)) Dispositivos[i] = Dispositivos[i] with { Activo = false };
        return Task.CompletedTask;
    }

    public Task MarcarUsoAsync(IReadOnlyCollection<Guid> ids, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
            for (var i = 0; i < Dispositivos.Count; i++)
                if (ids.Contains(Dispositivos[i].IdDispositivo)) Dispositivos[i] = Dispositivos[i] with { UltimoUso = ahora };
        return Task.CompletedTask;
    }

    public Task<long?> ReclamarAsync(string tipo, Guid idCuenta, Guid idIncidente, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var previa = Enviadas.FindIndex(e => e.Tipo == tipo && e.IdCuenta == idCuenta && e.IdIncidente == idIncidente);
            if (previa >= 0 && Enviadas[previa].Resultado == ResultadosNotificacion.Fallido)
            {
                // A failed send is claimed again by the outbox retry (T30); any other result is never sent twice.
                Enviadas[previa] = Enviadas[previa] with { Fecha = ahora, Resultado = ResultadosNotificacion.Pendiente };
                return Task.FromResult<long?>(Enviadas[previa].Id);
            }
            if (previa >= 0) return Task.FromResult<long?>(null);
            var id = nextNotificacion++;
            Enviadas.Add((id, tipo, idCuenta, idIncidente, ahora, ResultadosNotificacion.Pendiente));
            return Task.FromResult<long?>(id);
        }
    }

    public Task<long?> ReclamarSinIncidenteAsync(string tipo, Guid idCuenta, DateTimeOffset ahora, CancellationToken cancellationToken) =>
        ReclamarAsync(tipo, idCuenta, Guid.Empty, ahora, cancellationToken);

    public Task RegistrarResultadoAsync(long idNotificacion, string resultado, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var i = Enviadas.FindIndex(e => e.Id == idNotificacion);
            if (i >= 0) Enviadas[i] = Enviadas[i] with { Resultado = resultado };
        }
        return Task.CompletedTask;
    }
}

/// <summary>A row of the in-memory <c>dbo.NotificacionesPendientes</c>.</summary>
internal sealed record FilaBandeja(long IdTrabajo, string Tipo, string Datos, string Estado, int Intentos, DateTimeOffset ProximoIntento, DateTimeOffset FechaCreacion, DateTimeOffset? FechaFin, string? UltimoError);

/// <summary>In-memory <c>dbo.NotificacionesPendientes</c> (script 20) with the semantics of SqlBandejaNotificaciones.</summary>
internal sealed class InMemoryBandejaNotificaciones : IBandejaNotificaciones
{
    private readonly object sync = new();
    private long next = 1;
    public List<FilaBandeja> Filas { get; } = new();

    public FilaBandeja[] Snapshot() { lock (sync) return Filas.ToArray(); }

    public Task<long> AgregarAsync(SolicitudNotificacion solicitud, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var fila = new FilaBandeja(next++, solicitud.Tipo, solicitud.ToJson(), EstadosTrabajoNotificacion.Pendiente, 0, ahora, ahora, null, null);
            Filas.Add(fila);
            return Task.FromResult(fila.IdTrabajo);
        }
    }

    public Task<IReadOnlyList<TrabajoNotificacion>> TomarAsync(DateTimeOffset ahora, DateTimeOffset bloqueadoHasta, int maximo, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var tomados = new List<TrabajoNotificacion>();
            foreach (var fila in Filas.Where(f => f.Estado == EstadosTrabajoNotificacion.Pendiente && f.ProximoIntento <= ahora)
                         .OrderBy(f => f.ProximoIntento).ThenBy(f => f.IdTrabajo).Take(maximo).ToList())
            {
                var tomada = fila with { Intentos = fila.Intentos + 1, ProximoIntento = bloqueadoHasta };
                Filas[Filas.IndexOf(fila)] = tomada;
                tomados.Add(new TrabajoNotificacion(tomada.IdTrabajo, SolicitudNotificacion.FromJson(tomada.Datos), tomada.Intentos));
            }
            return Task.FromResult<IReadOnlyList<TrabajoNotificacion>>(tomados);
        }
    }

    public Task ReprogramarAsync(long idTrabajo, DateTimeOffset proximoIntento, string error, CancellationToken cancellationToken)
    {
        Actualizar(idTrabajo, f => f.Estado == EstadosTrabajoNotificacion.Pendiente ? f with { ProximoIntento = proximoIntento, UltimoError = error } : f);
        return Task.CompletedTask;
    }

    public Task FinalizarAsync(long idTrabajo, string estado, DateTimeOffset ahora, string? error, CancellationToken cancellationToken)
    {
        Actualizar(idTrabajo, f => f.Estado == EstadosTrabajoNotificacion.Pendiente ? f with { Estado = estado, FechaFin = ahora, UltimoError = error } : f);
        return Task.CompletedTask;
    }

    public Task<int> PurgarAsync(DateTimeOffset finalizadosAntesDe, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult(Filas.RemoveAll(f => f.Estado != EstadosTrabajoNotificacion.Pendiente && f.FechaFin < finalizadosAntesDe));
    }

    /// <summary>Simulates a process that took a row and stopped before finishing it (the row stays taken until the lease ends).</summary>
    public void Tomada(long idTrabajo, DateTimeOffset bloqueadoHasta, int intentos) =>
        Actualizar(idTrabajo, f => f with { Intentos = intentos, ProximoIntento = bloqueadoHasta });

    private void Actualizar(long idTrabajo, Func<FilaBandeja, FilaBandeja> cambio)
    {
        lock (sync)
        {
            var i = Filas.FindIndex(f => f.IdTrabajo == idTrabajo);
            if (i >= 0) Filas[i] = cambio(Filas[i]);
        }
    }
}

/// <summary>Incident photos over <see cref="InMemoryIncidentes"/>, like SqlIncidenteFotosRepository.</summary>
internal sealed class InMemoryIncidenteFotos(InMemoryIncidentes incidentes) : IIncidenteFotosRepository
{
    public Task<IReadOnlyList<FotoVencida>> ListarVencidasAsync(DateTimeOffset limite, int maximo, CancellationToken cancellationToken) =>
        Task.FromResult(incidentes.FotosVencidas(limite, maximo));

    public Task<bool> MarcarFotoEliminadaAsync(Guid idIncidente, DateTimeOffset ahora, CancellationToken cancellationToken) =>
        Task.FromResult(incidentes.MarcarFotoEliminada(idIncidente, ahora));
}

/// <summary>Records every send; the result per token is configurable; can throw.</summary>
internal sealed class FakePushSender : IPushSender
{
    public bool Configurado { get; set; } = true;
    public ConcurrentQueue<(string[] Tokens, MensajePush Mensaje)> Envios { get; } = new();
    public Func<string, EstadoEnvioPush> Resultado { get; set; } = _ => EstadoEnvioPush.Enviado;
    public Exception? Throw { get; set; }

    public Task<IReadOnlyList<EstadoEnvioPush>> EnviarAsync(IReadOnlyList<string> tokens, MensajePush mensaje, CancellationToken cancellationToken)
    {
        if (Throw is not null) throw Throw;
        Envios.Enqueue((tokens.ToArray(), mensaje));
        return Task.FromResult<IReadOnlyList<EstadoEnvioPush>>(tokens.Select(Resultado).ToList());
    }
}

/// <summary>An incidents host plus Etapa 8 (places, devices, notifications, retention) over in-memory storage and the grid H3.</summary>
internal sealed class NotificacionesHost : IAsyncDisposable
{
    public required IncidentesHost Incidentes { get; init; }
    public required InMemoryNotificaciones Datos { get; init; }
    public required GridH3 H3 { get; init; }
    public required GridVecindad Vecindad { get; init; }
    public required FakePushSender Sender { get; init; }
    public required InMemoryBandejaNotificaciones Bandeja { get; init; }

    public AlertaHost Host => Incidentes.Host;
    public ColaNotificaciones Cola => Host.App.Services.GetRequiredService<ColaNotificaciones>();
    public RetencionFotosService Retencion => Host.App.Services.GetRequiredService<RetencionFotosService>();

    public static async Task<NotificacionesHost> StartAsync(IReadOnlyDictionary<string, string?>? settings = null, Action<IServiceCollection>? services = null, string? grafo = null, Action<Microsoft.AspNetCore.Builder.WebApplication>? extraMap = null)
    {
        var h3 = new GridH3();
        var vecindad = new GridVecindad();
        var sender = new FakePushSender();
        var bandeja = new InMemoryBandejaNotificaciones();
        InMemoryNotificaciones? datos = null;
        var incidentes = await IncidentesHost.StartAsync(grafo: grafo, settings: settings, extra: (s, configuration) =>
        {
            s.AddSingleton<IH3Indexer>(h3);
            s.AddSingleton<IH3Vecindad>(vecindad);
            s.AddSingleton<IPushSender>(sender);
            s.AddSingleton<IBandejaNotificaciones>(bandeja);
            s.AddSingleton(sp =>
            {
                datos ??= new InMemoryNotificaciones(sp.GetRequiredService<ICuentaRepository>() as InMemoryCuentas ?? throw new InvalidOperationException());
                return datos;
            });
            s.AddSingleton<ILugarRepository>(sp => sp.GetRequiredService<InMemoryNotificaciones>());
            s.AddSingleton<IDispositivoPushRepository>(sp => sp.GetRequiredService<InMemoryNotificaciones>());
            s.AddSingleton<INotificacionRepository>(sp => sp.GetRequiredService<InMemoryNotificaciones>());
            s.AddSingleton<IIncidenteFotosRepository>(sp => new InMemoryIncidenteFotos((InMemoryIncidentes)sp.GetRequiredService<IIncidenteRepository>()));
            services?.Invoke(s);
            s.AddAlertaNotificaciones(configuration);
        }, extraMap: app =>
        {
            app.MapAlertaNotificaciones();
            extraMap?.Invoke(app);
        });
        return new NotificacionesHost
        {
            Incidentes = incidentes,
            Datos = incidentes.Host.App.Services.GetRequiredService<InMemoryNotificaciones>(),
            H3 = h3,
            Vecindad = vecindad,
            Sender = sender,
            Bandeja = bandeja
        };
    }

    public ValueTask DisposeAsync() => Incidentes.DisposeAsync();

    public Task<HttpResponseMessage> GuardarLugar(string bearer, string? nombre, double? lat, double? lon, bool? recibirAvisos = null) =>
        Host.Send(HttpMethod.Post, "/api/lugares", bearer, new { nombre, lat, lon, recibirAvisos });

    public async Task<Guid> GuardarLugarOk(string bearer, string nombre, (double Lat, double Lon) punto, bool recibirAvisos = true)
    {
        var response = await GuardarLugar(bearer, nombre, punto.Lat, punto.Lon, recibirAvisos);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await IncidentesHost.Data(response)).GetProperty("id").GetGuid();
    }

    public Task<HttpResponseMessage> RegistrarDispositivo(string bearer, string? token, string? plataforma = "Android", bool? avisosPendientes = null) =>
        Host.Send(HttpMethod.Post, "/api/push/dispositivos", bearer, new { token, plataforma, avisosPendientes });

    public async Task<Guid> RegistrarDispositivoOk(string bearer, string token, bool avisosPendientes = false)
    {
        var response = await RegistrarDispositivo(bearer, token, "Android", avisosPendientes);
        Assert.True(response.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await IncidentesHost.Data(response)).GetProperty("id").GetGuid();
    }

    /// <summary>Waits until the background sender processed at least <paramref name="trabajos"/> queued jobs.</summary>
    public async Task EsperarProcesados(long trabajos, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (Cola.Procesados < trabajos)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Procesados {Cola.Procesados} de {trabajos}.");
            await Task.Delay(10);
        }
    }

    public static async Task<JsonElement> Data(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
}
