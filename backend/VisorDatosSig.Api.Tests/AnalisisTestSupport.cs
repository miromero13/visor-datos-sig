using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using AlertaCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace VisorDatosSig.Api.Tests;

/// <summary>In-memory dbo.TiposServicio seeded with the 10 Santa Cruz 2026–2027 categories.</summary>
internal sealed class InMemoryTiposServicio : ITiposServicioRepository
{
    private readonly object sync = new();
    public List<TipoServicioCatalogo> Filas { get; } = TiposServicio.CatalogoPorDefecto.ToList();

    public Task<IReadOnlyList<TipoServicioCatalogo>> ListarAsync(bool soloActivos, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult<IReadOnlyList<TipoServicioCatalogo>>(
                Filas.Where(t => !soloActivos || t.Activo).OrderBy(t => t.Orden).ThenBy(t => t.Codigo).ToList());
    }

    public Task<TipoServicioCatalogo?> ObtenerAsync(string codigo, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult(Filas.FirstOrDefault(t => string.Equals(t.Codigo, codigo, StringComparison.OrdinalIgnoreCase)));
    }

    public Task<TipoServicioCatalogo> GuardarAsync(TipoServicioCatalogo tipo, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var idx = Filas.FindIndex(t => string.Equals(t.Codigo, tipo.Codigo, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) Filas[idx] = tipo;
            else Filas.Add(tipo);
            return Task.FromResult(tipo);
        }
    }
}

/// <summary>In-memory dbo.Servicios supporting CRUD, sync and VerificadoManual protection.</summary>
internal sealed class InMemoryServicios : IServiciosRepository
{
    private readonly object sync = new();
    public List<ServicioEmergencia> Filas { get; } = new();
    public int Lecturas;

    public Task<IReadOnlyList<ServicioEmergencia>> ListarAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Lecturas);
        lock (sync) return Task.FromResult<IReadOnlyList<ServicioEmergencia>>(Filas.Where(f => f.Activo).ToList());
    }

    public Task<IReadOnlyList<ServicioEmergencia>> ListarAdminAsync(bool incluirInactivos, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult<IReadOnlyList<ServicioEmergencia>>(Filas.Where(f => incluirInactivos || f.Activo).ToList());
    }

    public Task<ServicioEmergencia?> ObtenerAsync(int idServicio, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult(Filas.FirstOrDefault(f => f.IdServicio == idServicio));
    }

    public Task<ServicioEmergencia> CrearAsync(ServicioWriteModel m, string? actor, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var nextId = Filas.Count == 0 ? 1 : Filas.Max(f => f.IdServicio) + 1;
            var nuevo = new ServicioEmergencia(
                nextId, m.Tipo, m.Nombre, m.Lat, m.Lon,
                m.Fuente ?? "Registro manual del equipo", ahora, null, null,
                m.Direccion, m.ReferenciaZona, m.Telefono, m.Horario,
                m.EstadoOperativo, OrigenesServicio.Manual, m.VerificadoManual,
                m.Notas, m.MetadatosJson, true, ahora);
            Filas.Add(nuevo);
            return Task.FromResult(nuevo);
        }
    }

    public Task<ServicioEmergencia?> ActualizarAsync(int idServicio, ServicioWriteModel m, string? actor, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var idx = Filas.FindIndex(f => f.IdServicio == idServicio);
            if (idx < 0) return Task.FromResult<ServicioEmergencia?>(null);
            var actual = Filas[idx];
            var actualizado = actual with
            {
                Tipo = m.Tipo,
                Nombre = m.Nombre,
                Lat = m.Lat,
                Lon = m.Lon,
                Fuente = m.Fuente ?? actual.Fuente,
                FechaFuente = ahora,
                Direccion = m.Direccion,
                ReferenciaZona = m.ReferenciaZona,
                Telefono = m.Telefono,
                Horario = m.Horario,
                EstadoOperativo = m.EstadoOperativo,
                VerificadoManual = m.VerificadoManual,
                Notas = m.Notas,
                MetadatosJson = m.MetadatosJson,
                ActualizadoEn = ahora
            };
            Filas[idx] = actualizado;
            return Task.FromResult<ServicioEmergencia?>(actualizado);
        }
    }

    public Task<ServicioEmergencia?> CambiarActivoAsync(int idServicio, bool activo, string? actor, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var idx = Filas.FindIndex(f => f.IdServicio == idServicio);
            if (idx < 0) return Task.FromResult<ServicioEmergencia?>(null);
            var actualizado = Filas[idx] with { Activo = activo, ActualizadoEn = ahora };
            Filas[idx] = actualizado;
            return Task.FromResult<ServicioEmergencia?>(actualizado);
        }
    }

    public Task<ResultadoSyncAplicada> AplicarSincronizacionAsync(IReadOnlyList<ServicioSyncWriteItem> items, string? actor, DateTimeOffset ahora, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            int ins = 0, act = 0, omi = 0;
            foreach (var item in items)
            {
                var idx = Filas.FindIndex(f => string.Equals(f.OsmTipo, item.OsmTipo, StringComparison.OrdinalIgnoreCase) && f.OsmId == item.OsmId);
                if (idx >= 0)
                {
                    var cur = Filas[idx];
                    if (cur.VerificadoManual) { omi++; continue; }
                    Filas[idx] = cur with
                    {
                        Tipo = item.Tipo,
                        Nombre = item.Nombre ?? cur.Nombre,
                        Lat = item.Lat,
                        Lon = item.Lon,
                        Direccion = item.Direccion ?? cur.Direccion,
                        ReferenciaZona = item.ReferenciaZona ?? cur.ReferenciaZona,
                        Telefono = item.Telefono ?? cur.Telefono,
                        Horario = item.Horario ?? cur.Horario,
                        MetadatosJson = item.MetadatosJson ?? cur.MetadatosJson,
                        Fuente = item.Fuente,
                        FechaFuente = item.FechaFuente,
                        Origen = OrigenesServicio.Overpass,
                        ActualizadoEn = ahora
                    };
                    act++;
                }
                else
                {
                    var nextId = Filas.Count == 0 ? 1 : Filas.Max(f => f.IdServicio) + 1;
                    Filas.Add(new ServicioEmergencia(
                        nextId, item.Tipo, item.Nombre, item.Lat, item.Lon,
                        item.Fuente, item.FechaFuente, item.OsmTipo, item.OsmId,
                        item.Direccion, item.ReferenciaZona, item.Telefono, item.Horario,
                        EstadosOperativosServicio.PorVerificar, OrigenesServicio.Overpass,
                        false, null, item.MetadatosJson, true, ahora));
                    ins++;
                }
            }
            return Task.FromResult(new ResultadoSyncAplicada(ins, act, omi));
        }
    }
}

internal sealed class InMemoryHexagonos : IHexagonosRepository
{
    private readonly object sync = new();
    public List<PoblacionHex> Filas { get; } = new();

    public Task<IReadOnlyList<PoblacionHex>> ListarAsync(CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult<IReadOnlyList<PoblacionHex>>(Filas.OrderBy(f => f.IdHex).ToList());
    }

    public Task<ResultadoExpansionHexagonos> ExpandirAsync(IReadOnlyList<long> celdas, string fuente, DateOnly fechaFuente, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var existentes = Filas.Select(f => f.IdHex).ToHashSet();
            var unicas = celdas.Distinct().ToList();
            var ins = 0;
            foreach (var c in unicas)
            {
                if (existentes.Add(c))
                {
                    Filas.Add(new PoblacionHex(c, 0m, fuente, fechaFuente, "ExpansionPanel"));
                    ins++;
                }
            }
            return Task.FromResult(new ResultadoExpansionHexagonos(ins, unicas.Count - ins));
        }
    }

    public Task<int> EliminarExpansionAsync(IReadOnlyList<long> celdas, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var set = celdas.ToHashSet();
            return Task.FromResult(Filas.RemoveAll(f => set.Contains(f.IdHex) && f.Origen == "ExpansionPanel"));
        }
    }
}

internal sealed class InMemorySusceptibilidad : ISusceptibilidadRepository
{
    public List<(int IdInstantanea, SusceptibilidadFila Fila)> Filas { get; } = new();
    public Task<IReadOnlyList<SusceptibilidadFila>> ListarAsync(int idInstantanea, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SusceptibilidadFila>>(Filas.Where(f => f.IdInstantanea == idInstantanea).Select(f => f.Fila).ToList());
}

internal sealed class FakeConteoReportes : IConteoReportesSource
{
    public List<ConteoCelda> Conteos { get; } = new();
    public List<FiltroConcentracion> Filtros { get; } = new();
    public Task<IReadOnlyList<ConteoCelda>> ContarAsync(FiltroConcentracion filtro, CancellationToken cancellationToken)
    {
        Filtros.Add(filtro);
        return Task.FromResult<IReadOnlyList<ConteoCelda>>(Conteos.ToList());
    }
}

/// <summary>In-memory dbo.EscenariosAccesibilidad + dbo.ResultadosAccesibilidad with the semantics of SqlEscenarioRepository.</summary>
internal sealed class InMemoryEscenarios : IEscenarioRepository
{
    private readonly object sync = new();
    private int next = 1;
    public List<EscenarioGuardado> Escenarios { get; } = new();
    public List<(int IdEscenario, string TipoServicio, ResultadoCelda Celda)> Resultados { get; } = new();

    public Task<EscenarioGuardado> GuardarAsync(NuevoEscenario e, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            var guardado = new EscenarioGuardado(next++, e.Tipo, e.Nombre, e.Fecha, e.Instante, e.IdArchivoGrafo, e.IdInstantanea, e.SumaGrafo,
                e.SumaServicios, e.MaxAjusteM, e.Tramos, e.Resumen, e.DuracionCalculoMs);
            Escenarios.Add(guardado);
            foreach (var (tipo, celdas) in e.Resultados)
                foreach (var celda in celdas) Resultados.Add((guardado.IdEscenario, tipo, celda));
            return Task.FromResult(guardado);
        }
    }

    public Task<IReadOnlyList<EscenarioGuardado>> ListarAsync(int maximo, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult<IReadOnlyList<EscenarioGuardado>>(Escenarios.OrderByDescending(e => e.IdEscenario).Take(maximo).ToList());
    }

    public Task<EscenarioGuardado?> ObtenerAsync(int idEscenario, CancellationToken cancellationToken)
    {
        lock (sync) return Task.FromResult(Escenarios.FirstOrDefault(e => e.IdEscenario == idEscenario));
    }

    public Task<IReadOnlyList<ResultadoCelda>> ResultadosAsync(int idEscenario, string tipoServicio, CancellationToken cancellationToken)
    {
        lock (sync)
            return Task.FromResult<IReadOnlyList<ResultadoCelda>>(Resultados
                .Where(r => r.IdEscenario == idEscenario && r.TipoServicio == tipoServicio)
                .Select(r => r.Celda).OrderBy(c => c.IdHex).ToList());
    }
}

/// <summary>An Alerta host with the routing and analysis endpoints over a fixture graph and in-memory storage.</summary>
internal sealed class AnalisisHost : IAsyncDisposable
{
    /// <summary>Points of the grilla fixture (the origin points of its accesibilidad-simulado query).</summary>
    public static readonly (double Lat, double Lon) PuntoA = (-17.7800200, -63.1796000);
    public static readonly (double Lat, double Lon) PuntoB = (-17.7849700, -63.1754000);
    public const string FechaServicios = "2026-12-07T21:21:35+00:00";
    public const string FuenteOsm = "© colaboradores de OpenStreetMap (ODbL), Geofabrik bolivia-latest.osm.pbf";

    public required RuteoHost Ruteo { get; init; }
    public required InMemoryTiposServicio TiposServicioRepo { get; init; }
    public required InMemoryServicios Servicios { get; init; }
    public required InMemoryHexagonos Hexagonos { get; init; }
    public required InMemorySusceptibilidad Susceptibilidad { get; init; }
    public required FakeConteoReportes Conteos { get; init; }
    public required InMemoryEscenarios Escenarios { get; init; }

    public AlertaHost Host => Ruteo.Host;

    public static ServicioEmergencia Servicio(int id, string tipo, (double Lat, double Lon) punto, string? nombre = null) =>
        new(id, tipo, nombre ?? tipo + " " + id, punto.Lat, punto.Lon, FuenteOsm, DateTimeOffset.Parse(FechaServicios, CultureInfo.InvariantCulture), "N", 1000 + id);

    public static async Task<AnalisisHost> StartAsync(
        string? grafo = "grilla",
        IReadOnlyDictionary<string, string?>? settings = null,
        Action<InMemoryServicios>? servicios = null,
        Action<InMemoryRestricciones>? seed = null)
    {
        var tipos = new InMemoryTiposServicio();
        var s = new InMemoryServicios();
        if (servicios is null)
        {
            s.Filas.Add(Servicio(1, "Hospital", PuntoA, "Hospital A"));
            s.Filas.Add(Servicio(2, "Bomberos", PuntoB, "Bomberos B"));
        }
        else servicios(s);
        var hexagonos = new InMemoryHexagonos();
        var susceptibilidad = new InMemorySusceptibilidad();
        var conteos = new FakeConteoReportes();
        var escenarios = new InMemoryEscenarios();
        var values = new Dictionary<string, string?>();
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>()) values[key] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var ruteo = await RuteoHost.StartAsync(grafo, settings, seed, extraServices: services =>
        {
            services.AddSingleton<ITiposServicioRepository>(tipos);
            services.AddSingleton<IServiciosRepository>(s);
            services.AddSingleton<IHexagonosRepository>(hexagonos);
            services.AddSingleton<ISusceptibilidadRepository>(susceptibilidad);
            services.AddSingleton<IConteoReportesSource>(conteos);
            services.AddSingleton<IEscenarioRepository>(escenarios);
            services.AddAlertaAnalisis(configuration);
        }, extraMap: app => app.MapAlertaAnalisis());
        return new AnalisisHost { Ruteo = ruteo, TiposServicioRepo = tipos, Servicios = s, Hexagonos = hexagonos, Susceptibilidad = susceptibilidad, Conteos = conteos, Escenarios = escenarios };
    }

    public Task<string> ConRoles(params string[] roles) => Ruteo.ConRoles(roles);
    public Task<string> Ciudadano() => Ruteo.Ciudadano();
    public Task<HttpResponseMessage> Get(string path, string? bearer = null) => Host.Send(HttpMethod.Get, path, bearer);
    public Task<HttpResponseMessage> Post(string path, object body, string? bearer) => Host.Send(HttpMethod.Post, path, bearer, body);

    public static async Task<JsonElement> Data(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");

    /// <summary>(idHex, costoMs) of each hexagon feature of an accessibility result, in response order.</summary>
    public static (string IdHex, long? CostoMs)[] Costos(JsonElement resultado) =>
        resultado.GetProperty("hexagonos").GetProperty("features").EnumerateArray()
            .Select(f => f.GetProperty("properties"))
            .Select(p => (p.GetProperty("idHex").GetString()!, p.GetProperty("costoMs").ValueKind == JsonValueKind.Null ? (long?)null : p.GetProperty("costoMs").GetInt64()))
            .ToArray();

    public static string Hex(ulong cell) => cell.ToString("x", CultureInfo.InvariantCulture);

    public ValueTask DisposeAsync() => Ruteo.DisposeAsync();
}
