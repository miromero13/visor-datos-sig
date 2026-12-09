namespace VisorDatosSig.Api;

/// <summary>
/// Deletes an Alerta Cruceña account (Google Play requirement, D19, §14). Runs every registered
/// <see cref="ICuentaDatosEliminables"/> step, then <see cref="ICuentaRepository.MarcarEliminadaAsync"/>, then revokes the
/// account's sessions. If a step fails the account stays active and the whole deletion can be retried.
/// </summary>
public sealed class CuentaEliminacionService(ICuentaRepository cuentas, IEnumerable<ICuentaDatosEliminables> pasos, SessionRegistry sessions, ILogger<CuentaEliminacionService> logger)
{
    /// <returns>False when the account does not exist or is already deleted.</returns>
    public async Task<bool> EliminarAsync(Guid idCuenta, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var cuenta = await cuentas.FindAsync(idCuenta, cancellationToken);
        if (cuenta is null || cuenta.Estado == EstadosCuenta.Eliminada) return false;
        // Checked before any data is removed; MarcarEliminadaAsync repeats the check atomically.
        if (await cuentas.EsUltimoAdministradorActivoAsync(idCuenta, cancellationToken)) throw new UltimoAdministradorException();
        foreach (var paso in pasos)
        {
            await paso.EliminarAsync(idCuenta, now, cancellationToken);
            logger.LogInformation("Account deletion step {Step} completed for account {IdCuenta}.", paso.Nombre, idCuenta);
        }
        var eliminada = await cuentas.MarcarEliminadaAsync(idCuenta, now, cancellationToken);
        sessions.RevokeAll(SessionRegistry.CuentaSubject(idCuenta));
        return eliminada;
    }
}
