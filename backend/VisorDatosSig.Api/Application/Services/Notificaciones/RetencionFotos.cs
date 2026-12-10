namespace VisorDatosSig.Api;

/// <summary>A stored photo older than the retention period.</summary>
public sealed record FotoVencida(Guid Id, string Clave);

/// <summary>Photos of incidents in SQL Server (columns FotoClave/FotoEliminadaEn of <c>dbo.Incidentes</c>).</summary>
public interface IIncidenteFotosRepository
{
    /// <summary>Incidents with a photo not deleted yet and <c>FechaReporte &lt;= limite</c>, oldest first, at most <paramref name="maximo"/>.</summary>
    Task<IReadOnlyList<FotoVencida>> ListarVencidasAsync(DateTimeOffset limite, int maximo, CancellationToken cancellationToken);

    /// <summary>Sets <c>FotoEliminadaEn</c> only if still NULL; touches no other column (the incident and its account stay, D19).</summary>
    Task<bool> MarcarFotoEliminadaAsync(Guid idIncidente, DateTimeOffset ahora, CancellationToken cancellationToken);
}

/// <summary>A kind of photo under the 90-day retention (§14.2): incident reports now, crew executions when Etapa 7 adds them.</summary>
public interface IFuenteFotosVencidas
{
    string Nombre { get; }
    Task<IReadOnlyList<FotoVencida>> ListarAsync(DateTimeOffset limite, int maximo, CancellationToken cancellationToken);
    /// <summary>Deletes the file from the private store (folder or bucket); a missing file is not an error.</summary>
    Task BorrarArchivoAsync(FotoVencida foto, CancellationToken cancellationToken);
    Task<bool> MarcarEliminadaAsync(FotoVencida foto, DateTimeOffset ahora, CancellationToken cancellationToken);
}

/// <summary>Configuration of the retention job. Environment names: <c>Retencion__IntervaloSegundos</c> (3600) and <c>Retencion__LoteMaximo</c> (200).</summary>
public sealed class RetencionOptions
{
    /// <summary>D19, §14.2 (final): photos are deleted after 90 days.</summary>
    public const int DiasFotos = 90;

    public TimeSpan Intervalo { get; init; } = TimeSpan.FromHours(1);
    public int LoteMaximo { get; init; } = 200;

    public static RetencionOptions From(IConfiguration configuration) => new()
    {
        Intervalo = TimeSpan.FromSeconds(NotificacionOptions.Entero(configuration, "Retencion:IntervaloSegundos", 3600, 1, 7 * 24 * 3600)),
        LoteMaximo = NotificacionOptions.Entero(configuration, "Retencion:LoteMaximo", 200, 1, 10_000)
    };
}

/// <summary>Incident report photos: <c>dbo.Incidentes</c> rows and the files of <see cref="IncidenteFotoStore"/>.</summary>
public sealed class FotosDeIncidentes(IIncidenteFotosRepository repositorio, IncidenteFotoStore store) : IFuenteFotosVencidas
{
    public string Nombre => "incidentes";
    public Task<IReadOnlyList<FotoVencida>> ListarAsync(DateTimeOffset limite, int maximo, CancellationToken cancellationToken) => repositorio.ListarVencidasAsync(limite, maximo, cancellationToken);
    public Task BorrarArchivoAsync(FotoVencida foto, CancellationToken cancellationToken) => store.BorrarAsync(foto.Clave, cancellationToken);
    public Task<bool> MarcarEliminadaAsync(FotoVencida foto, DateTimeOffset ahora, CancellationToken cancellationToken) => repositorio.MarcarFotoEliminadaAsync(foto.Id, ahora, cancellationToken);
}

/// <summary>
/// Retention (PT-29, V16, D19, §14.2): every photo whose report is more than <see cref="RetencionOptions.DiasFotos"/>
/// days old is deleted from the private store and marked with <c>FotoEliminadaEn</c>; the incident and its link to the
/// account stay. The file goes first, then the mark, so a failure leaves the photo for the next pass. Idempotent.
/// </summary>
public sealed class RetencionFotosService(IEnumerable<IFuenteFotosVencidas> fuentes, RetencionOptions options, TimeProvider time, ILogger<RetencionFotosService> logger)
{
    /// <returns>Photos deleted in this pass.</returns>
    public async Task<int> EjecutarAsync(CancellationToken cancellationToken = default)
    {
        var total = 0;
        foreach (var fuente in fuentes)
        {
            var borradas = 0;
            var fallidas = new HashSet<Guid>();
            // Every photo is tried once per pass; a failed one is skipped by later batches (no endless loop).
            var vistas = new HashSet<Guid>();
            while (true)
            {
                var ahora = time.GetUtcNow();
                var lote = (await fuente.ListarAsync(ahora.AddDays(-RetencionOptions.DiasFotos), options.LoteMaximo + fallidas.Count, cancellationToken))
                    .Where(f => vistas.Add(f.Id)).ToList();
                if (lote.Count == 0) break;
                foreach (var foto in lote)
                {
                    try
                    {
                        await fuente.BorrarArchivoAsync(foto, cancellationToken);
                        if (await fuente.MarcarEliminadaAsync(foto, ahora, cancellationToken)) borradas++;
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        fallidas.Add(foto.Id);
                        logger.LogError(exception, "Retención: no se pudo borrar la foto de {Fuente} {Id}; se reintenta en la próxima pasada.", fuente.Nombre, foto.Id);
                    }
                }
            }
            if (borradas > 0 || fallidas.Count > 0)
                logger.LogInformation("Retención: {Borradas} fotos de {Fuente} borradas por tener más de {Dias} días; {Fallidas} quedan para la próxima pasada.", borradas, fuente.Nombre, RetencionOptions.DiasFotos, fallidas.Count);
            total += borradas;
        }
        return total;
    }
}

/// <summary>Runs <see cref="RetencionFotosService"/> every <c>Retencion:IntervaloSegundos</c>; the first pass runs one interval after start.</summary>
internal sealed class RetencionFotosHostedService(RetencionFotosService servicio, RetencionOptions options, ILogger<RetencionFotosHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Intervalo);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await servicio.EjecutarAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "Retención: falló la pasada; se reintenta en la próxima.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
