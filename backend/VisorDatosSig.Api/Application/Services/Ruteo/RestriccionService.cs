using AlertaCore;

namespace VisorDatosSig.Api;

/// <summary>Raised when a restriction cannot be managed because no road graph is loaded.</summary>
public sealed class GrafoNoDisponibleException() : InvalidOperationException(RuteoEndpoints.SinGrafo);

public enum EstadoRevalidacion
{
    Ok,
    /// <summary>The restriction does not exist, is inactive, has ended or already belongs to the loaded snapshot.</summary>
    NoPendiente,
    /// <summary>A requested segment is not in the loaded graph (<see cref="ResultadoRevalidacion.TramoDesconocido"/>).</summary>
    TramoDesconocido
}

/// <summary>Outcome of <see cref="RestriccionService.RevalidarAsync"/>: the old restriction (now inactive) and the new ones.</summary>
public sealed record ResultadoRevalidacion(EstadoRevalidacion Estado, RestriccionTramo? Anterior, IReadOnlyList<RestriccionTramo> Nuevas, long? TramoDesconocido = null);

/// <summary>
/// Internal management of <c>dbo.RestriccionesTramo</c> (PT-17). No generic endpoint: Etapa 5 (<see cref="IncidenteService"/>)
/// calls it when a validator confirms an incident whose type affects routing (D29, D39), and
/// <c>POST /api/restricciones/{id}/revalidar</c> re-validates un-remapped ones (<see cref="RevalidarAsync"/>). Every change rebuilds the in-memory
/// restrictions used by <c>POST /api/rutas</c>. Restrictions are stored against the snapshot of the loaded graph.
/// </summary>
public sealed class RestriccionService(GrafoVigenteService grafos, IRestriccionRepository repositorio, TimeProvider time)
{
    /// <summary>Adds a restriction to a segment of the loaded graph.</summary>
    /// <exception cref="ArgumentException">Unknown segment, a Penalizacion factor below 1000, a factor on a Bloqueo, or Hasta ≤ Desde.</exception>
    /// <exception cref="GrafoNoDisponibleException">No graph is loaded.</exception>
    public async Task<RestriccionTramo> AgregarAsync(NuevaRestriccion restriccion, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(restriccion);
        var estado = grafos.Estado ?? throw new GrafoNoDisponibleException();
        if (!estado.Grafo.Geometria.ContainsKey(restriccion.IdTramo))
            throw new ArgumentException($"El tramo {restriccion.IdTramo} no existe en el grafo vigente.", nameof(restriccion));
        switch (restriccion.Tipo)
        {
            case RestrictionKind.Penalizacion when restriccion.Factor is not >= 1000:
                throw new ArgumentException("Una penalización necesita un factor en milésimas mayor o igual a 1000.", nameof(restriccion));
            case RestrictionKind.Bloqueo when restriccion.Factor is not null:
                throw new ArgumentException("Un bloqueo no lleva factor.", nameof(restriccion));
            case not (RestrictionKind.Bloqueo or RestrictionKind.Penalizacion):
                throw new ArgumentException("Tipo de restricción no válido.", nameof(restriccion));
        }
        if (restriccion.Hasta is { } hasta && hasta <= restriccion.Desde)
            throw new ArgumentException("La vigencia debe terminar después de empezar.", nameof(restriccion));

        var creada = await repositorio.InsertarAsync(estado.Grafo.Archivo.IdInstantanea, restriccion, time.GetUtcNow(), cancellationToken);
        await grafos.RefrescarRestriccionesAsync(cancellationToken);
        return creada;
    }

    /// <summary>Takes a restriction out of service (<c>Activa = 0</c>). False if it does not exist or was already inactive.</summary>
    public async Task<bool> ExpirarAsync(long idRestriccion, CancellationToken cancellationToken = default)
    {
        var expirada = await repositorio.ExpirarAsync(idRestriccion, time.GetUtcNow(), cancellationToken);
        if (expirada) await grafos.RefrescarRestriccionesAsync(cancellationToken);
        return expirada;
    }

    /// <summary>Every restriction of an incident (any snapshot, active or not).</summary>
    public Task<IReadOnlyList<RestriccionTramo>> ListarDeIncidenteAsync(Guid idIncidente, CancellationToken cancellationToken = default) =>
        repositorio.ListarDeIncidenteAsync(idIncidente, cancellationToken);

    /// <summary>Takes every active restriction of an incident out of service (resolve or expire, plan Etapa 5); returns the ones it expired.</summary>
    public async Task<IReadOnlyList<RestriccionTramo>> ExpirarDeIncidenteAsync(Guid idIncidente, CancellationToken cancellationToken = default)
    {
        var ahora = time.GetUtcNow();
        var expiradas = new List<RestriccionTramo>();
        foreach (var restriccion in await repositorio.ListarDeIncidenteAsync(idIncidente, cancellationToken))
            if (restriccion.Activa && await repositorio.ExpirarAsync(restriccion.IdRestriccion, ahora, cancellationToken))
                expiradas.Add(restriccion with { Activa = false });
        if (expiradas.Count > 0) await grafos.RefrescarRestriccionesAsync(cancellationToken);
        return expiradas;
    }

    /// <summary>Active restrictions a graph reload could not re-map to the loaded snapshot (L22); routing ignores them.</summary>
    /// <exception cref="GrafoNoDisponibleException">No graph is loaded.</exception>
    public Task<IReadOnlyList<RestriccionTramo>> ListarSinRemapearAsync(CancellationToken cancellationToken = default)
    {
        var estado = grafos.Estado ?? throw new GrafoNoDisponibleException();
        return repositorio.ListarSinRemapearAsync(estado.Grafo.Archivo.IdInstantanea, time.GetUtcNow(), cancellationToken);
    }

    /// <summary>
    /// Re-validation of a restriction a reload could not re-map (L22): with <paramref name="tramos"/> it moves to those
    /// segments of the loaded snapshot (same type, factor, end and incident; it starts now, or later if it had not started);
    /// without them it is expired. The new restrictions are stored first and the old one is expired last: if another
    /// re-validation expired it meanwhile, the new ones are expired again and the result is <see cref="EstadoRevalidacion.NoPendiente"/>.
    /// </summary>
    /// <exception cref="GrafoNoDisponibleException">No graph is loaded.</exception>
    public async Task<ResultadoRevalidacion> RevalidarAsync(long idRestriccion, IReadOnlyList<long>? tramos, CancellationToken cancellationToken = default)
    {
        var estado = grafos.Estado ?? throw new GrafoNoDisponibleException();
        var ahora = time.GetUtcNow();
        var pendiente = (await repositorio.ListarSinRemapearAsync(estado.Grafo.Archivo.IdInstantanea, ahora, cancellationToken))
            .FirstOrDefault(r => r.IdRestriccion == idRestriccion);
        if (pendiente is null) return new ResultadoRevalidacion(EstadoRevalidacion.NoPendiente, null, []);
        foreach (var tramo in tramos ?? [])
            if (!estado.Grafo.Geometria.ContainsKey(tramo)) return new ResultadoRevalidacion(EstadoRevalidacion.TramoDesconocido, pendiente, [], tramo);

        var nuevas = new List<RestriccionTramo>();
        var desde = pendiente.Desde > ahora ? pendiente.Desde : ahora;
        foreach (var tramo in tramos ?? [])
            nuevas.Add(await AgregarAsync(new NuevaRestriccion(tramo, pendiente.Tipo, pendiente.Factor, desde, pendiente.Hasta, pendiente.IdIncidente), cancellationToken));
        if (!await ExpirarAsync(idRestriccion, cancellationToken))
        {
            foreach (var nueva in nuevas) await ExpirarAsync(nueva.IdRestriccion, cancellationToken);
            return new ResultadoRevalidacion(EstadoRevalidacion.NoPendiente, null, []);
        }
        return new ResultadoRevalidacion(EstadoRevalidacion.Ok, pendiente with { Activa = false }, nuevas);
    }

    /// <summary>Active restrictions of the loaded snapshot that have not ended (including ones that start later).</summary>
    /// <exception cref="GrafoNoDisponibleException">No graph is loaded.</exception>
    public Task<IReadOnlyList<RestriccionTramo>> ListarActivasAsync(CancellationToken cancellationToken = default)
    {
        var estado = grafos.Estado ?? throw new GrafoNoDisponibleException();
        return repositorio.ListarActivasAsync(estado.Grafo.Archivo.IdInstantanea, time.GetUtcNow(), cancellationToken);
    }
}
