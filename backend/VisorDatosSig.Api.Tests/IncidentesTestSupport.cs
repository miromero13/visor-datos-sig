using System.Collections.Concurrent;
using System.Data.SqlTypes;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace VisorDatosSig.Api.Tests;

/// <summary>In-memory dbo.Incidentes / TiposIncidente / EntidadesResponsables with the semantics of SqlIncidenteRepository.</summary>
internal sealed class InMemoryIncidentes : IIncidenteRepository
{
    private readonly object sync = new();
    private int nextEntidad = 1;
    // Seeds of scripts 25 (priority) and 29 (types that generate crew orders).
    public Dictionary<int, TipoIncidente> Tipos { get; } = CatalogoIncidentes.Tipos.ToDictionary(t => t.IdTipo,
        t => t with
        {
            Prioridad = t.Codigo is "CalleBloqueada" or "CanalDesbordado" ? 1 : t.Prioridad,
            GeneraOrdenCuadrilla = t.Codigo is "SumideroTapado" or "CanalDesbordado" or "CalleAnegada" or "CalleBloqueada"
        });
    public Dictionary<int, EntidadResponsable> Entidades { get; } = new();
    public Dictionary<Guid, Incidente> Filas { get; } = new();

    public Incidente? Get(Guid id)
    {
        lock (sync) return Filas.GetValueOrDefault(id);
    }

    public Task<IReadOnlyList<TipoIncidente>> ListarTiposAsync(CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult<IReadOnlyList<TipoIncidente>>(Tipos.Values.OrderBy(t => t.IdTipo).ToList());
    }

    public Task<ActualizacionTipoIncidente?> ActualizarTipoAsync(int idTipo, CambioTipoIncidente cambio, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (!Tipos.TryGetValue(idTipo, out var tipo)) return Task.FromResult<ActualizacionTipoIncidente?>(null);
            var actualizado = tipo with
            {
                FactorPenalizacion = cambio.FactorPenalizacion ?? tipo.FactorPenalizacion,
                RadioPenalizacionM = cambio.RadioPenalizacionM ?? tipo.RadioPenalizacionM,
                VigenciaPorDefectoHoras = cambio.VigenciaPorDefectoHoras ?? tipo.VigenciaPorDefectoHoras,
                Prioridad = cambio.CambiarPrioridad ? cambio.Prioridad : tipo.Prioridad,
                GeneraOrdenCuadrilla = cambio.GeneraOrdenCuadrilla ?? tipo.GeneraOrdenCuadrilla
            };
            var modificado = !(cambio.CambiarPrioridad || cambio.GeneraOrdenCuadrilla is not null) || actualizado != tipo;
            if (modificado) Tipos[idTipo] = actualizado;
            return Task.FromResult<ActualizacionTipoIncidente?>(new(actualizado, modificado));
        }
    }

    public Task<IReadOnlyList<EntidadResponsable>> ListarEntidadesAsync(CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult<IReadOnlyList<EntidadResponsable>>(Entidades.Values.OrderBy(e => e.Nombre).ToList());
    }

    public Task<EntidadResponsable> CrearEntidadAsync(DatosEntidad d, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var entidad = new EntidadResponsable(nextEntidad++, d.Nombre, d.CanalOficialUrl, d.CanalOficialTexto, d.Verificado, d.FuenteVerificacion, d.Activa);
            Entidades[entidad.IdEntidad] = entidad;
            return Task.FromResult(entidad);
        }
    }

    public Task<EntidadResponsable?> ActualizarEntidadAsync(int idEntidad, DatosEntidad d, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (!Entidades.ContainsKey(idEntidad)) return Task.FromResult<EntidadResponsable?>(null);
            var entidad = new EntidadResponsable(idEntidad, d.Nombre, d.CanalOficialUrl, d.CanalOficialTexto, d.Verificado, d.FuenteVerificacion, d.Activa);
            Entidades[idEntidad] = entidad;
            return Task.FromResult<EntidadResponsable?>(entidad);
        }
    }

    public Task InsertarAsync(Incidente incidente, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (Filas.Values.Any(i => i.CodigoSeguimiento == incidente.CodigoSeguimiento)) throw new InvalidOperationException("duplicate code");
            Filas.Add(incidente.IdIncidente, incidente);
        }
        return Task.CompletedTask;
    }

    public Task<Incidente?> ObtenerAsync(Guid idIncidente, CancellationToken cancellationToken) => Task.FromResult(Get(idIncidente));

    public Task<PaginaIncidentes> ListarAsync(FiltroIncidentes f, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var all = Filas.Values
                .Where(i => f.Estados.Count == 0 || f.Estados.Contains(i.Estado))
                .Where(i => f.IdTipos.Count == 0 || f.IdTipos.Contains(i.IdTipo))
                .Where(i => f.Bbox is null || f.Bbox.Contiene(i.Lat, i.Lon));
            var ordenados = f.OrdenarPorPrioridad
                ? all.OrderBy(i => Tipos[i.IdTipo].Prioridad is null)
                     .ThenBy(i => Tipos[i.IdTipo].Prioridad).ThenBy(i => i.FechaReporte).ThenBy(i => new SqlGuid(i.IdIncidente))
                : all.OrderByDescending(i => i.FechaReporte);
            return Task.FromResult(new PaginaIncidentes(ordenados.Skip((f.Page - 1) * f.PageSize).Take(f.PageSize).ToList(), all.Count(), f.Page, f.PageSize));
        }
    }

    public Task<IReadOnlyList<Incidente>> ListarDeCuentaAsync(Guid idCuenta, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult<IReadOnlyList<Incidente>>(Filas.Values.Where(i => i.IdCuentaReportante == idCuenta).OrderByDescending(i => i.FechaReporte).ToList());
    }

    public Task<IReadOnlyList<Incidente>> ListarPublicosAsync(Bbox? bbox, IReadOnlyCollection<int> idTipos, DateTimeOffset ahora, int maximo, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult<IReadOnlyList<Incidente>>(Filas.Values
                .Where(i => EstadosIncidente.Publicos.Contains(i.Estado) && (i.VigenteHasta is null || i.VigenteHasta > ahora))
                .Where(i => idTipos.Count == 0 || idTipos.Contains(i.IdTipo))
                .Where(i => bbox is null || bbox.Contiene(i.Lat, i.Lon))
                .OrderByDescending(i => i.FechaReporte).Take(maximo).ToList());
    }

    public Task<IReadOnlyList<Incidente>> ListarPendientesAsync(int idTipo, DateTimeOffset desde, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult<IReadOnlyList<Incidente>>(Filas.Values
                .Where(i => i.Estado == EstadosIncidente.Pendiente && i.IdTipo == idTipo && i.FechaReporte >= desde)
                .OrderByDescending(i => i.FechaReporte).ToList());
    }

    public Task<IReadOnlyList<Incidente>> ListarVencidosAsync(DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult<IReadOnlyList<Incidente>>(Filas.Values
                .Where(i => EstadosIncidente.Publicos.Contains(i.Estado) && i.VigenteHasta is { } hasta && hasta <= ahora).ToList());
    }

    public Task<bool> ActualizarAsync(Incidente incidente, string estadoEsperado, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (!Filas.TryGetValue(incidente.IdIncidente, out var actual) || actual.Estado != estadoEsperado) return Task.FromResult(false);
            // Immutable columns keep their stored value, like the SQL UPDATE.
            Filas[incidente.IdIncidente] = incidente with
            {
                CodigoSeguimiento = actual.CodigoSeguimiento,
                FechaReporte = actual.FechaReporte,
                Origen = actual.Origen,
                IdCuentaReportante = actual.IdCuentaReportante,
                CuentaDesvinculadaEn = actual.CuentaDesvinculadaEn,
                Lat = actual.Lat,
                Lon = actual.Lon,
                FotoClave = actual.FotoClave,
                // Written only by the retention job (MarcarFotoEliminadaAsync), never by a transition.
                FotoEliminadaEn = actual.FotoEliminadaEn
            };
            return Task.FromResult(true);
        }
    }

    /// <summary>Like SqlIncidenteFotosRepository.ListarVencidasAsync.</summary>
    public IReadOnlyList<FotoVencida> FotosVencidas(DateTimeOffset limite, int maximo)
    {
        lock (sync)
            return Filas.Values.Where(i => i.FotoClave is not null && i.FotoEliminadaEn is null && i.FechaReporte <= limite)
                .OrderBy(i => i.FechaReporte).Take(maximo).Select(i => new FotoVencida(i.IdIncidente, i.FotoClave!)).ToList();
    }

    /// <summary>Like SqlIncidenteFotosRepository.MarcarFotoEliminadaAsync: only FotoEliminadaEn, only once.</summary>
    public bool MarcarFotoEliminada(Guid id, DateTimeOffset ahora)
    {
        lock (sync)
        {
            if (!Filas.TryGetValue(id, out var actual) || actual.FotoEliminadaEn is not null) return false;
            Filas[id] = actual with { FotoEliminadaEn = ahora };
            return true;
        }
    }

    public Task DesvincularCuentaAsync(Guid idCuenta, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            foreach (var incidente in Filas.Values.Where(i => i.IdCuentaReportante == idCuenta).ToList())
                Filas[incidente.IdIncidente] = incidente with { IdCuentaReportante = null, CuentaDesvinculadaEn = ahora };
            Claves.RemoveAll(c => c.IdCuenta == idCuenta);
        }
        return Task.CompletedTask;
    }

    /// <summary>dbo.IncidentesIdempotencia: unique per (IdCuenta, Clave), exact (binary) comparison.</summary>
    public List<RegistroIdempotencia> Claves { get; } = new();

    public Task<RegistroIdempotencia?> BuscarIdempotenciaAsync(Guid idCuenta, string clave, DateTimeOffset desde, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult(Claves.FirstOrDefault(c => c.IdCuenta == idCuenta && c.Clave == clave && c.FechaRegistro >= desde));
    }

    public Task<RegistroIdempotencia?> InsertarConIdempotenciaAsync(Incidente incidente, RegistroIdempotencia registro, DateTimeOffset desde, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            Claves.RemoveAll(c => c.IdCuenta == registro.IdCuenta && c.Clave == registro.Clave && c.FechaRegistro < desde);
            if (Claves.FirstOrDefault(c => c.IdCuenta == registro.IdCuenta && c.Clave == registro.Clave) is { } previo) return Task.FromResult<RegistroIdempotencia?>(previo);
            InsertarAsync(incidente, cancellationToken);
            Claves.Add(registro);
            return Task.FromResult<RegistroIdempotencia?>(null);
        }
    }

    public Task<int> BorrarIdempotenciaVencidaAsync(DateTimeOffset desde, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult(Claves.RemoveAll(c => c.FechaRegistro < desde));
    }
}

/// <summary>
/// An Alerta host with the routing and incident endpoints over a fixture graph (real native library), in-memory
/// storage, a hand-moved clock and a temporary private photo folder (deleted on dispose).
/// </summary>
internal sealed class IncidentesHost : IAsyncDisposable
{
    // dos_caminos: 50 (-17.78, -63.18) —60— 51 (-17.78, -63.178); 50 —61— 52 (-17.781, -63.179) —62— 51.
    public static readonly (double Lat, double Lon) SobreTramo60 = (-17.7801, -63.179);
    public static readonly (double Lat, double Lon) Origen = (-17.7801, -63.1799);   // on 61, 10 % from node 50
    public static readonly (double Lat, double Lon) Destino = (-17.7801, -63.1781);  // on 62, 10 % from node 51

    public required AlertaHost Host { get; init; }
    public required InMemoryIncidentes Incidentes { get; init; }
    public required InMemoryRestricciones Restricciones { get; init; }
    public required ManualTime Reloj { get; init; }
    public required string FotosPath { get; init; }

    public GrafoVigenteService Grafos => Host.App.Services.GetRequiredService<GrafoVigenteService>();
    public IncidenteService Servicio => Host.App.Services.GetRequiredService<IncidenteService>();
    public Uri BaseAddress => Host.Client.BaseAddress!;

    /// <param name="extra">Registrations after the defaults (a later registration of a service wins), e.g. Etapa 8.</param>
    public static async Task<IncidentesHost> StartAsync(string? grafo = "dos_caminos", IReadOnlyDictionary<string, string?>? settings = null, Action<IServiceCollection, IConfiguration>? extra = null, Action<WebApplication>? extraMap = null)
    {
        var fuente = new FakeArchivoGrafo { Actual = grafo is null ? null : Fixtures.Archivo(grafo) };
        var restricciones = new InMemoryRestricciones();
        var incidentes = new InMemoryIncidentes();
        var reloj = new ManualTime(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        var fotos = Directory.CreateTempSubdirectory("alerta-incidentes-").FullName;
        var values = new Dictionary<string, string?>
        {
            ["Ruteo:DirectorioGrafo"] = Fixtures.Directory,
            ["Ruteo:IntervaloRecargaSegundos"] = "3600",
            ["Incidentes:FotosPath"] = fotos,
            ["Incidentes:IntervaloExpiracionSegundos"] = "3600",
            ["RateLimits:Incidentes:PermitLimit"] = "100"
        };
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>()) values[key] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var host = await AlertaHost.StartAsync(
            configure: c => { foreach (var (key, value) in values) c[key] = value; },
            services: s =>
            {
                s.AddSingleton<TimeProvider>(reloj);
                s.AddSingleton<IArchivoGrafoVigenteSource>(fuente);
                s.AddSingleton<IRestriccionRepository>(restricciones);
                s.AddSingleton<IRutasSolicitadasRepository>(new InMemoryRutasSolicitadas());
                s.AddSingleton<IH3Indexer>(new FakeH3());
                s.AddSingleton<IIncidenteRepository>(incidentes);
                s.AddAlertaRuteo(configuration);
                s.AddAlertaIncidentes(configuration);
                extra?.Invoke(s, configuration);
            },
            map: app =>
            {
                app.UseWebSockets();
                app.MapAlertaRuteo();
                app.MapAlertaIncidentes();
                extraMap?.Invoke(app);
            });
        return new IncidentesHost { Host = host, Incidentes = incidentes, Restricciones = restricciones, Reloj = reloj, FotosPath = fotos };
    }

    public async ValueTask DisposeAsync()
    {
        await Host.DisposeAsync();
        try { Directory.Delete(FotosPath, recursive: true); } catch (IOException) { }
    }

    private int cuentas;

    /// <summary>A new citizen account (Google) and its Bearer token.</summary>
    public async Task<(string Token, Guid Id)> Ciudadano()
    {
        var n = Interlocked.Increment(ref cuentas);
        var (token, id, _) = await Host.SignInAsync("sub-ciudadano-" + n, $"ciudadano{n}@example.com", "Ciudadana " + n);
        return (token, id);
    }

    public async Task<(string Token, Guid Id)> ConRoles(params string[] roles)
    {
        var n = Interlocked.Increment(ref cuentas);
        var cuenta = Host.Store.Add("Persona " + n, $"equipo{n}@example.com", roles: roles);
        return (await Host.SignInAs(cuenta), cuenta.Id);
    }

    public Task<HttpResponseMessage> Reportar(string? bearer, int idTipo, (double Lat, double Lon) punto, string? descripcion = null, byte[]? foto = null, string fotoNombre = "foto.jpg")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(idTipo.ToString()), "idTipo" },
            { new StringContent(punto.Lat.ToString(System.Globalization.CultureInfo.InvariantCulture)), "lat" },
            { new StringContent(punto.Lon.ToString(System.Globalization.CultureInfo.InvariantCulture)), "lon" }
        };
        if (descripcion is not null) form.Add(new StringContent(descripcion), "descripcion");
        if (foto is not null) form.Add(new ByteArrayContent(foto) { Headers = { ContentType = new MediaTypeHeaderValue("image/jpeg") } }, "foto", fotoNombre);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/incidentes") { Content = form };
        if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return Host.Client.SendAsync(request);
    }

    /// <summary>Reports and returns the new incident id (asserting 201).</summary>
    public async Task<Guid> ReportarOk(string bearer, int idTipo, (double Lat, double Lon) punto, string? descripcion = null, byte[]? foto = null)
    {
        var response = await Reportar(bearer, idTipo, punto, descripcion, foto);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return Guid.Parse((await Data(response)).GetProperty("id").GetString()!);
    }

    public Task<HttpResponseMessage> Accion(string? bearer, Guid id, string accion, object? body = null) =>
        Host.Send(HttpMethod.Post, $"/api/incidentes/{id}/{accion}", bearer, body ?? new { });

    public Task<HttpResponseMessage> Get(string? bearer, string path) => Host.Send(HttpMethod.Get, path, bearer);

    /// <summary>Route between two points computed by the graph (no OSRM geometry); returns the traversed segments or the result.</summary>
    public async Task<(string Resultado, long[] Tramos)> Ruta(string bearer, (double Lat, double Lon) o, (double Lat, double Lon) d)
    {
        var response = await Host.Send(HttpMethod.Post, "/api/rutas", bearer, new { origen = RuteoHost.Punto(o.Lat, o.Lon), destino = RuteoHost.Punto(d.Lat, d.Lon), canal = "App" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = await RuteoHost.Data(response);
        var resultado = data.GetProperty("resultado").GetString()!;
        return (resultado, resultado == "Ruta" ? RuteoHost.Tramos(data) : []);
    }

    /// <summary>Sets the penalty factor and radius of a type through the admin endpoint.</summary>
    public async Task ConfigurarPenalizacion(int idTipo, int factor, int radioM)
    {
        var (admin, _) = await ConRoles(RolesAlerta.Administrador);
        var response = await Host.Send(HttpMethod.Put, $"/api/admin/tipos-incidente/{idTipo}", admin, new { factorPenalizacion = factor, radioPenalizacionM = radioM });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    public static async Task<JsonElement> Data(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
}

/// <summary>
/// Minimal SignalR client (JSON hub protocol over a raw WebSocket, negotiation skipped) so the tests need no extra
/// package: handshake, then collects every invocation message.
/// </summary>
internal sealed class HubTestClient : IAsyncDisposable
{
    private const char Separator = '\u001e';
    private readonly ClientWebSocket socket;
    private readonly CancellationTokenSource stop = new();
    private readonly Task loop;
    public ConcurrentQueue<(string Target, JsonElement Argument)> Mensajes { get; } = new();

    private HubTestClient(ClientWebSocket socket)
    {
        this.socket = socket;
        loop = Task.Run(ReadLoop);
    }

    /// <summary>Connects with <c>?access_token=</c>; returns the HTTP status of a refused upgrade instead of a client.</summary>
    public static async Task<(HubTestClient? Client, HttpStatusCode Status)> ConnectAsync(Uri baseAddress, string? token)
    {
        var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        var uri = new UriBuilder(baseAddress) { Scheme = "ws", Path = "/hubs/operacion", Query = token is null ? "" : "access_token=" + Uri.EscapeDataString(token) }.Uri;
        try
        {
            await socket.ConnectAsync(uri, CancellationToken.None);
        }
        catch (WebSocketException)
        {
            var status = socket.HttpStatusCode;
            socket.Dispose();
            return (null, status);
        }
        await socket.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}" + Separator), WebSocketMessageType.Text, true, CancellationToken.None);
        var buffer = new byte[4096];
        var result = await socket.ReceiveAsync(buffer, CancellationToken.None);
        var handshake = Encoding.UTF8.GetString(buffer, 0, result.Count).TrimEnd(Separator);
        if (handshake != "{}") throw new InvalidOperationException("Handshake failed: " + handshake);
        return (new HubTestClient(socket), HttpStatusCode.SwitchingProtocols);
    }

    private async Task ReadLoop()
    {
        var buffer = new byte[64 * 1024];
        var pending = new StringBuilder();
        try
        {
            while (!stop.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(buffer, stop.Token);
                if (result.MessageType == WebSocketMessageType.Close) break;
                pending.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                var text = pending.ToString();
                var last = text.LastIndexOf(Separator);
                if (last < 0) continue;
                foreach (var frame in text[..last].Split(Separator, StringSplitOptions.RemoveEmptyEntries))
                {
                    using var doc = JsonDocument.Parse(frame);
                    if (doc.RootElement.GetProperty("type").GetInt32() != 1) continue; // only invocations
                    Mensajes.Enqueue((doc.RootElement.GetProperty("target").GetString()!, doc.RootElement.GetProperty("arguments")[0].Clone()));
                }
                pending.Clear().Append(text[(last + 1)..]);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or WebSocketException) { }
    }

    /// <summary>Waits until a message for <paramref name="target"/> matching <paramref name="match"/> arrives.</summary>
    public async Task<JsonElement> EsperarAsync(string target, Func<JsonElement, bool>? match = null, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            foreach (var (t, argument) in Mensajes)
                if (t == target && (match?.Invoke(argument) ?? true)) return argument;
            await Task.Delay(20);
        }
        throw new TimeoutException($"No llegó {target}. Recibidos: {string.Join(", ", Mensajes.Select(m => m.Target))}");
    }

    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        try { await loop; } catch { }
        socket.Dispose();
        stop.Dispose();
    }
}
