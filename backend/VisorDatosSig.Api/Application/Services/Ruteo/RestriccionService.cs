using AlertaCore;

namespace VisorDatosSig.Api;

/// <summary>Raised when a restriction cannot be managed because no road graph is loaded.</summary>
public sealed class GrafoNoDisponibleException() : InvalidOperationException(RuteoEndpoints.SinGrafo);

/// <summary>
/// Internal management of <c>dbo.RestriccionesTramo</c> (PT-17). No public endpoint yet: Etapa 5 (T12) calls it when a
/// validator confirms an incident whose type affects routing (D29, D39). Every change rebuilds the in-memory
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

    /// <summary>Active restrictions of the loaded snapshot that have not ended (including ones that start later).</summary>
    /// <exception cref="GrafoNoDisponibleException">No graph is loaded.</exception>
    public Task<IReadOnlyList<RestriccionTramo>> ListarActivasAsync(CancellationToken cancellationToken = default)
    {
        var estado = grafos.Estado ?? throw new GrafoNoDisponibleException();
        return repositorio.ListarActivasAsync(estado.Grafo.Archivo.IdInstantanea, time.GetUtcNow(), cancellationToken);
    }
}
