namespace VisorDatosSig.Api;

/// <summary>
/// Hook of <see cref="IncidenteService"/> for other modules (Etapa 8 notifications): called after a report is stored and
/// after every stored state change, once the real-time events were published. Implementations must be quick (queue the
/// work) and must not throw; <see cref="IncidenteService"/> still logs and swallows any failure so that a report or a
/// transition never fails because of an observer.
/// </summary>
public interface IIncidenteObservador
{
    /// <summary>A citizen report was stored (state Pendiente).</summary>
    Task ReportadoAsync(Incidente incidente, TipoIncidente tipo, CancellationToken cancellationToken);

    /// <summary>A transition was stored: <paramref name="antes"/> is the state read, <paramref name="despues"/> the state written.</summary>
    Task EstadoCambiadoAsync(Incidente antes, Incidente despues, TipoIncidente? tipo, CancellationToken cancellationToken);
}
