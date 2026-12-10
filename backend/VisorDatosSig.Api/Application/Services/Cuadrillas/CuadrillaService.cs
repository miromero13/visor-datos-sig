namespace VisorDatosSig.Api;

/// <summary>Outcome of a crew order action. <see cref="Estado"/> maps to the HTTP status; <see cref="Mensaje"/> is the ProblemDetails detail.</summary>
public sealed record ResultadoOrden(int Estado, string? Mensaje, OrdenCuadrilla? Orden)
{
    public static ResultadoOrden Falla(int estado, string mensaje) => new(estado, mensaje, null);
    public static ResultadoOrden Bien(OrdenCuadrilla orden, int estado = 200) => new(estado, null, orden);
}

/// <summary>A parsed execution request; <see cref="Hash"/> identifies its payload for the Idempotency-Key.</summary>
public sealed record SolicitudEjecucion(Guid IdOrden, string Clave, string Hash, string Resultado, string? Observacion, double? Lat, double? Lon, DateTimeOffset FechaDispositivo, SanitizedEvidenceImage? Foto);

public enum EstadoEjecucion
{
    Creada,
    Repetida,
    ClaveConOtraEjecucion,
    NoEncontrada,
    Cerrada
}

public sealed record ResultadoEjecucion(EstadoEjecucion Estado, EjecucionCuadrilla? Ejecucion, OrdenCuadrilla? Orden);

/// <summary>
/// Crew orders (plan Etapa 7, §7.4; T22): Correctiva orders from a Validado incident whose type has the «Genera orden de
/// cuadrilla» switch on (<see cref="TipoIncidente.GeneraOrdenCuadrilla"/>, T74), assigned to an active Cuadrilla account; cancellation,
/// reassignment and the idempotent execution. A Resuelto execution resolves the incident and lifts its restrictions in the
/// same transaction as the execution (<see cref="ICuadrillaRepository.RegistrarEjecucionAsync"/>) and then announces it
/// through <see cref="IncidenteService.ResueltoPorCuadrillaAsync"/>. See <c>backend/docs/cuadrillas.md</c>.
/// </summary>
public sealed class CuadrillaService(
    ICuadrillaRepository repositorio,
    IIncidenteRepository incidentes,
    IncidenteService servicioIncidentes,
    RestriccionService restricciones,
    GrafoVigenteService grafos,
    ICuentaRepository cuentas,
    IncidenteFotoStore fotos,
    IOperacionEventos eventos,
    AuthAuditService audit,
    TimeProvider time,
    ILogger<CuadrillaService> logger,
    IEnumerable<IOrdenCuadrillaObservador> observadores)
{
    public const string NoExiste = "La orden no existe.";
    public const string NoCuadrilla = "La cuenta elegida no es una cuadrilla activa.";
    public const string Concurrente = "La orden cambió mientras la revisabas. Actualizá la lista y volvé a intentar.";

    /// <summary>422 detail naming the types whose switch is on, by id: «A, B o C»; or that none is enabled.</summary>
    public static string NoGeneraOrden(IEnumerable<TipoIncidente> tipos)
    {
        var nombres = tipos.Where(t => t.GeneraOrdenCuadrilla).OrderBy(t => t.IdTipo).Select(t => t.Nombre).ToList();
        if (nombres.Count == 0)
            return "Ningún tipo de incidente genera órdenes de cuadrilla. Pedile a un administrador que lo habilite en «Tipos de incidente».";
        var lista = nombres.Count == 1 ? nombres[0] : $"{string.Join(", ", nombres.Take(nombres.Count - 1))} o {nombres[^1]}";
        return $"Solo los incidentes de tipo {lista} generan órdenes de cuadrilla.";
    }

    /// <summary>True for an active account that has the Cuadrilla role.</summary>
    public async Task<bool> EsCuadrillaActivaAsync(Guid idCuenta, CancellationToken cancellationToken) =>
        await cuentas.FindAsync(idCuenta, cancellationToken) is { Estado: EstadosCuenta.Activa } cuenta && cuenta.Roles.Contains(RolesAlerta.Cuadrilla);

    public async Task<ResultadoOrden> CrearAsync(Guid idIncidente, Guid idCuenta, string prioridad, string? indicaciones, Guid idValidador, CancellationToken cancellationToken)
    {
        var incidente = await incidentes.ObtenerAsync(idIncidente, cancellationToken);
        if (incidente is null) return ResultadoOrden.Falla(404, "El incidente no existe.");
        var tipos = await servicioIncidentes.TiposAsync(cancellationToken);
        var tipo = tipos.GetValueOrDefault(incidente.IdTipo);
        if (tipo is not { GeneraOrdenCuadrilla: true }) return ResultadoOrden.Falla(422, NoGeneraOrden(tipos.Values));
        if (incidente.Estado != EstadosIncidente.Validado)
            return ResultadoOrden.Falla(409, $"Solo un incidente Validado genera una orden de cuadrilla; este está en estado {incidente.Estado}.");
        if (!await EsCuadrillaActivaAsync(idCuenta, cancellationToken)) return ResultadoOrden.Falla(422, NoCuadrilla);

        var orden = new OrdenCuadrilla(Guid.NewGuid(), idIncidente, idCuenta, TiposOrden.Correctiva, EstadosOrden.Asignada, prioridad, indicaciones, idValidador, time.GetUtcNow());
        if (await repositorio.InsertarOrdenAsync(orden, cancellationToken) is not null)
            return ResultadoOrden.Falla(409, "El incidente ya tiene una orden abierta. Reasignala o cancelala antes de crear otra.");
        audit.Record("AlertaOrdenCuadrillaCreada", login: "cuenta:" + idValidador, reason: $"orden:{orden.IdOrden};incidente:{idIncidente};cuadrilla:{idCuenta};prioridad:{prioridad}");
        await AsignadaAsync(orden, incidente, tipo, cancellationToken);
        return ResultadoOrden.Bien(orden, 201);
    }

    /// <summary>Creates a preventive crew order (rain alert E9.4, T26) through the same repository, audit and hub path.</summary>
    public async Task<ResultadoOrden> CrearPreventivaAsync(Guid idCuenta, string prioridad, string? indicaciones, Guid idValidador, CancellationToken cancellationToken)
    {
        if (!await EsCuadrillaActivaAsync(idCuenta, cancellationToken)) return ResultadoOrden.Falla(422, NoCuadrilla);
        var orden = new OrdenCuadrilla(Guid.NewGuid(), null, idCuenta, TiposOrden.Preventiva, EstadosOrden.Asignada, prioridad, indicaciones, idValidador, time.GetUtcNow());
        await repositorio.InsertarOrdenAsync(orden, cancellationToken);
        audit.Record("AlertaOrdenCuadrillaPreventivaCreada", login: "cuenta:" + idValidador, reason: $"orden:{orden.IdOrden};cuadrilla:{idCuenta};prioridad:{prioridad}");
        await AsignadaAsync(orden, null, null, cancellationToken);
        return ResultadoOrden.Bien(orden, 201);
    }

    public async Task<ResultadoOrden> CancelarAsync(Guid idOrden, Guid idValidador, string? motivo, CancellationToken cancellationToken)
    {
        var orden = await repositorio.ObtenerOrdenAsync(idOrden, cancellationToken);
        if (orden is null) return ResultadoOrden.Falla(404, NoExiste);
        if (!orden.Abierta) return ResultadoOrden.Falla(409, $"La orden ya está {orden.Estado}.");
        var cancelada = orden with { Estado = EstadosOrden.Cancelada, FechaCierre = time.GetUtcNow() };
        if (!await repositorio.ActualizarOrdenAsync(cancelada, orden.Estado, orden.IdCuenta, cancellationToken)) return ResultadoOrden.Falla(409, Concurrente);
        audit.Record("AlertaOrdenCuadrillaCancelada", login: "cuenta:" + idValidador, reason: $"orden:{idOrden};cuadrilla:{orden.IdCuenta};motivo:{Recortar(motivo)}");
        if (orden.IdCuenta is { } cuenta)
            await eventos.PublicarACuentaAsync(EventosOperacion.OrdenCuadrillaRetirada, new { idOrden, motivo = EstadosOrden.Cancelada }, cuenta, EventosOperacion.Cuadrillas, cancellationToken);
        await eventos.PublicarAsync(EventosOperacion.OrdenCuadrillaActualizada, await EquipoAsync(cancelada, cancellationToken), EventosOperacion.Revisores, cancellationToken);
        return ResultadoOrden.Bien(cancelada);
    }

    public async Task<ResultadoOrden> ReasignarAsync(Guid idOrden, Guid idCuenta, Guid idValidador, CancellationToken cancellationToken)
    {
        var orden = await repositorio.ObtenerOrdenAsync(idOrden, cancellationToken);
        if (orden is null) return ResultadoOrden.Falla(404, NoExiste);
        if (!orden.Abierta) return ResultadoOrden.Falla(409, $"La orden ya está {orden.Estado}.");
        if (orden.IdCuenta == idCuenta) return ResultadoOrden.Falla(400, "La orden ya está asignada a esa cuenta.");
        if (!await EsCuadrillaActivaAsync(idCuenta, cancellationToken)) return ResultadoOrden.Falla(422, NoCuadrilla);
        var reasignada = orden with { IdCuenta = idCuenta, Estado = EstadosOrden.Asignada, FechaAsignacion = time.GetUtcNow() };
        if (!await repositorio.ActualizarOrdenAsync(reasignada, orden.Estado, orden.IdCuenta, cancellationToken)) return ResultadoOrden.Falla(409, Concurrente);
        audit.Record("AlertaOrdenCuadrillaReasignada", login: "cuenta:" + idValidador, reason: $"orden:{idOrden};de:{orden.IdCuenta};a:{idCuenta}");
        if (orden.IdCuenta is { } anterior)
            await eventos.PublicarACuentaAsync(EventosOperacion.OrdenCuadrillaRetirada, new { idOrden, motivo = "Reasignada" }, anterior, EventosOperacion.Cuadrillas, cancellationToken);
        var incidente = reasignada.IdIncidente is { } idI ? await incidentes.ObtenerAsync(idI, cancellationToken) : null;
        var tipo = incidente is null ? null : (await servicioIncidentes.TiposAsync(cancellationToken)).GetValueOrDefault(incidente.IdTipo);
        await AsignadaAsync(reasignada, incidente, tipo, cancellationToken);
        return ResultadoOrden.Bien(reasignada);
    }

    /// <summary>Real time to the crew and the team, then the push hook (a failing observer is logged, never thrown).</summary>
    private async Task AsignadaAsync(OrdenCuadrilla orden, Incidente? incidente, TipoIncidente? tipo, CancellationToken cancellationToken)
    {
        if (orden.IdCuenta is { } cuenta)
            await eventos.PublicarACuentaAsync(EventosOperacion.OrdenCuadrillaAsignada, await CuadrillaAsync(orden, cancellationToken), cuenta, EventosOperacion.Cuadrillas, cancellationToken);
        await eventos.PublicarAsync(EventosOperacion.OrdenCuadrillaActualizada, await EquipoAsync(orden, cancellationToken), EventosOperacion.Revisores, cancellationToken);
        foreach (var observador in observadores)
        {
            try { await observador.OrdenAsignadaAsync(orden, incidente, tipo, cancellationToken); }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "AlertaCuadrillas: falló el observador {Observador}.", observador.GetType().Name);
            }
        }
    }

    /// <summary>
    /// Stores the execution exactly once per (account, key): the photo is written first and removed again when nothing was
    /// stored. A retry with the same payload gives <see cref="EstadoEjecucion.Repetida"/> with the stored execution.
    /// </summary>
    public async Task<ResultadoEjecucion> EjecutarAsync(Guid idCuenta, SolicitudEjecucion solicitud, CancellationToken cancellationToken)
    {
        var ahora = time.GetUtcNow();
        var id = Guid.NewGuid();
        string? clave = null;
        if (solicitud.Foto is not null) clave = await fotos.GuardarAsync(id, solicitud.Foto, cancellationToken, IncidenteFotoStore.PrefijoEjecucion);
        var ejecucion = new EjecucionCuadrilla(id, solicitud.IdOrden, idCuenta, solicitud.Clave, solicitud.Hash, solicitud.Resultado, solicitud.Observacion, clave, null,
            solicitud.Lat, solicitud.Lon, solicitud.FechaDispositivo, ahora);
        RegistroEjecucion registro;
        try
        {
            registro = await repositorio.RegistrarEjecucionAsync(ejecucion, ResultadosEjecucion.EstadoOrden(solicitud.Resultado),
                solicitud.Resultado == ResultadosEjecucion.Resuelto ? CierreIncidente.Resolver : null, cancellationToken);
        }
        catch
        {
            if (clave is not null) await fotos.BorrarEnSilencioAsync(clave);
            throw;
        }
        if (registro.Estado != ResultadoRegistroEjecucion.Creada && clave is not null) await fotos.BorrarEnSilencioAsync(clave);

        switch (registro.Estado)
        {
            case ResultadoRegistroEjecucion.Repetida:
                return string.Equals(registro.Ejecucion!.HashSolicitud, solicitud.Hash, StringComparison.OrdinalIgnoreCase)
                    ? new ResultadoEjecucion(EstadoEjecucion.Repetida, registro.Ejecucion, registro.Orden)
                    : new ResultadoEjecucion(EstadoEjecucion.ClaveConOtraEjecucion, null, null);
            case ResultadoRegistroEjecucion.NoEncontrada:
                return new ResultadoEjecucion(EstadoEjecucion.NoEncontrada, null, null);
            case ResultadoRegistroEjecucion.Cerrada:
                return new ResultadoEjecucion(EstadoEjecucion.Cerrada, null, registro.Orden);
        }

        var orden = registro.Orden!;
        audit.Record("AlertaEjecucionCuadrillaRegistrada", login: "cuenta:" + idCuenta, reason: $"orden:{orden.IdOrden};ejecucion:{id};resultado:{solicitud.Resultado};incidente:{orden.IdIncidente}");
        if (registro.EstadoIncidenteAnterior is { } anterior && orden.IdIncidente is { } idIncidente)
        {
            try
            {
                var despues = await incidentes.ObtenerAsync(idIncidente, cancellationToken);
                if (despues is not null)
                {
                    var ids = registro.RestriccionesLevantadas ?? [];
                    var levantadas = (await restricciones.ListarDeIncidenteAsync(idIncidente, cancellationToken)).Where(r => ids.Contains(r.IdRestriccion)).ToList();
                    await servicioIncidentes.ResueltoPorCuadrillaAsync(despues with { Estado = anterior, FechaCierre = null }, despues, levantadas, idCuenta, orden.IdOrden, cancellationToken);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Already committed: the announcement failing must not turn a stored execution into an error for the crew.
                logger.LogError(exception, "AlertaCuadrillas: la ejecución {IdEjecucion} resolvió el incidente {IdIncidente} pero no se pudo anunciar.", id, idIncidente);
            }
        }
        await eventos.PublicarAsync(EventosOperacion.EjecucionCuadrillaRegistrada, new
        {
            orden = await EquipoAsync(orden, cancellationToken),
            ejecucion = CuadrillaDtos.Ejecucion(registro.Ejecucion!)
        }, EventosOperacion.Revisores, cancellationToken);
        return new ResultadoEjecucion(EstadoEjecucion.Creada, registro.Ejecucion, orden);
    }

    // ---- DTOs ----

    /// <summary>For validators and administrators: the order, the crew (id and name; null after the account was deleted) and the incident.</summary>
    public async Task<object> EquipoAsync(OrdenCuadrilla orden, CancellationToken cancellationToken)
    {
        var cuenta = orden.IdCuenta is { } id ? await cuentas.FindAsync(id, cancellationToken) : null;
        var (incidente, tipo) = await IncidenteAsync(orden, cancellationToken);
        return CuadrillaDtos.Orden(orden, incidente, tipo, cuenta is null ? null : new { id = cuenta.Id, nombre = cuenta.Nombre }, incluirCuadrilla: true);
    }

    /// <summary>For the crew: the order with its incident, the affected (active restriction) and suggested segments and their geometry.</summary>
    public async Task<object> CuadrillaAsync(OrdenCuadrilla orden, CancellationToken cancellationToken)
    {
        var grafo = grafos.Estado?.Grafo;
        var (incidente, tipo) = await IncidenteAsync(orden, cancellationToken);
        IReadOnlyList<long> afectados = [];
        IReadOnlyList<long> sugeridos = [];
        if (incidente is not null)
        {
            afectados = (await restricciones.ListarDeIncidenteAsync(incidente.IdIncidente, cancellationToken))
                .Where(r => r.Activa && (grafo is null || r.IdInstantanea == grafo.Archivo.IdInstantanea)).Select(r => r.IdTramo).Distinct().ToList();
            sugeridos = tipo is null ? [] : servicioIncidentes.TramosSugeridos(incidente, tipo);
        }
        return CuadrillaDtos.OrdenCuadrilla(orden, incidente, tipo, afectados, sugeridos, grafo);
    }

    private async Task<(Incidente?, TipoIncidente?)> IncidenteAsync(OrdenCuadrilla orden, CancellationToken cancellationToken)
    {
        if (orden.IdIncidente is not { } id) return (null, null);
        var incidente = await incidentes.ObtenerAsync(id, cancellationToken);
        return (incidente, incidente is null ? null : (await servicioIncidentes.TiposAsync(cancellationToken)).GetValueOrDefault(incidente.IdTipo));
    }

    private static string Recortar(string? texto) =>
        string.IsNullOrWhiteSpace(texto) ? "" : new string(texto.Trim().Take(200).Select(c => char.IsControl(c) || c == ';' ? ' ' : c).ToArray());
}

/// <summary>JSON shapes of the crew module.</summary>
public static class CuadrillaDtos
{
    public static object Ejecucion(EjecucionCuadrilla e) => new
    {
        id = e.IdEjecucion,
        idOrden = e.IdOrden,
        resultado = e.Resultado,
        observacion = e.Observacion,
        lat = e.Lat,
        lon = e.Lon,
        fechaDispositivo = e.FechaDispositivo,
        fechaRecepcion = e.FechaRecepcion,
        tieneFoto = e.TieneFoto,
        fotoUrl = e.TieneFoto ? $"/api/cuadrillas/ejecuciones/{e.IdEjecucion}/foto" : null
    };

    private static object? Incidente(Incidente? i, TipoIncidente? tipo) => i is null ? null : new
    {
        id = i.IdIncidente,
        codigoSeguimiento = i.CodigoSeguimiento,
        idTipo = i.IdTipo,
        tipo = tipo?.Nombre,
        categoria = tipo?.Categoria,
        estado = i.Estado,
        lat = i.Lat,
        lon = i.Lon,
        descripcion = i.Descripcion,
        tieneFoto = i.TieneFoto,
        fotoUrl = IncidenteDtos.FotoUrl(i),
        vigenteHasta = i.VigenteHasta
    };

    public static object Orden(OrdenCuadrilla o, Incidente? incidente, TipoIncidente? tipo, object? cuadrilla, bool incluirCuadrilla, IReadOnlyList<EjecucionCuadrilla>? ejecuciones = null)
    {
        var baseDto = new Dictionary<string, object?>
        {
            ["id"] = o.IdOrden,
            ["tipo"] = o.Tipo,
            ["estado"] = o.Estado,
            ["prioridad"] = o.Prioridad,
            ["indicaciones"] = o.Indicaciones,
            ["fechaAsignacion"] = o.FechaAsignacion,
            ["fechaCierre"] = o.FechaCierre,
            ["ultimoResultado"] = o.UltimoResultado,
            ["incidente"] = Incidente(incidente, tipo)
        };
        if (incluirCuadrilla) baseDto["cuadrilla"] = cuadrilla;
        if (ejecuciones is not null) baseDto["ejecuciones"] = ejecuciones.Select(Ejecucion).ToList();
        return baseDto;
    }

    public static object OrdenCuadrilla(OrdenCuadrilla o, Incidente? incidente, TipoIncidente? tipo, IReadOnlyList<long> afectados, IReadOnlyList<long> sugeridos, GrafoCargado? grafo)
    {
        var dto = (Dictionary<string, object?>)Orden(o, incidente, tipo, null, incluirCuadrilla: false);
        dto["tramosAfectados"] = afectados;
        dto["tramosSugeridos"] = sugeridos;
        dto["tramosGeometria"] = TramosGeoJson.Coleccion(grafo, afectados.Concat(sugeridos).Distinct());
        return dto;
    }
}
