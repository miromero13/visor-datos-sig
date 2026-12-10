using System.Security.Cryptography;
using AlertaCore;

namespace VisorDatosSig.Api;

/// <summary>The graph file loaded in memory: the native graph, its bytes (served as-is), metadata and segment geometry.</summary>
public sealed class GrafoCargado
{
    internal GrafoCargado(AlertaGraph grafo, ArchivoGrafoVigente archivo, byte[] bytes, IReadOnlyDictionary<long, Coord[]> geometria)
    {
        Grafo = grafo;
        Archivo = archivo;
        Bytes = bytes;
        Geometria = geometria;
        Area = new TramosArea(geometria);
    }

    public AlertaGraph Grafo { get; }
    public ArchivoGrafoVigente Archivo { get; }
    public ReadOnlyMemory<byte> Bytes { get; }
    public IReadOnlyDictionary<long, Coord[]> Geometria { get; }
    internal TramosArea Area { get; }
}

/// <summary>Routing state swapped atomically: a graph and the active restrictions of its snapshot.</summary>
public sealed record EstadoRuteo(GrafoCargado Grafo, IReadOnlyList<RestriccionTramo> Restricciones);

public enum ResultadoRecarga
{
    /// <summary>The current file is the one already loaded; restrictions were refreshed.</summary>
    SinCambios,
    /// <summary>A new current file was loaded and swapped in.</summary>
    Cargado,
    /// <summary>There is no current file registered.</summary>
    SinArchivo,
    /// <summary>The current file is missing, unreadable, has another size or SHA-256, or is not a valid graph.</summary>
    Rechazado,
    /// <summary>The registry could not be read (database unavailable).</summary>
    Error
}

/// <summary>
/// Singleton holder of the current road graph (PT-16). Loads the file registered as current in <c>ArchivosGrafo</c>
/// from <see cref="RuteoOptions.DirectorioGrafo"/> after checking its size and SHA-256, and swaps it in atomically
/// when a new current file appears. Requests keep using the graph they read; a replaced graph is never disposed
/// explicitly (its <c>SafeHandle</c> is released by the finalizer once no request holds it), so a hot swap cannot
/// free memory under a running route. Also keeps the active restrictions of the loaded snapshot in memory.
/// If loading fails the previous graph stays in service; with no graph at all routing answers 503.
/// </summary>
public sealed class GrafoVigenteService(
    IArchivoGrafoVigenteSource fuente,
    IRestriccionRepository restricciones,
    RuteoOptions options,
    TimeProvider time,
    ILogger<GrafoVigenteService> logger)
{
    private readonly SemaphoreSlim recarga = new(1, 1);
    private EstadoRuteo? estado;

    /// <summary>The current state, or null when no graph has been loaded.</summary>
    public EstadoRuteo? Estado => Volatile.Read(ref estado);

    /// <summary>Checks the registry; loads and swaps a new current file, otherwise refreshes the restrictions.</summary>
    public async Task<ResultadoRecarga> RecargarAsync(CancellationToken cancellationToken = default)
    {
        await recarga.WaitAsync(cancellationToken);
        try
        {
            ArchivoGrafoVigente? archivo;
            try
            {
                archivo = await fuente.ObtenerAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "AlertaGrafo: no se pudo leer ArchivosGrafo; se mantiene el grafo actual.");
                return ResultadoRecarga.Error;
            }

            var actual = Estado;
            if (archivo is null)
            {
                if (actual is null) logger.LogWarning("AlertaGrafo: no hay ningún archivo de grafo vigente registrado; el ruteo responde 503.");
                else await RefrescarSinBloqueoAsync(actual, cancellationToken);
                return ResultadoRecarga.SinArchivo;
            }

            if (actual is not null && actual.Grafo.Archivo.IdArchivoGrafo == archivo.IdArchivoGrafo &&
                string.Equals(actual.Grafo.Archivo.Suma, archivo.Suma, StringComparison.OrdinalIgnoreCase))
            {
                await RefrescarSinBloqueoAsync(actual, cancellationToken);
                return ResultadoRecarga.SinCambios;
            }

            var cargado = Cargar(archivo);
            if (cargado is null) return ResultadoRecarga.Rechazado;
            IReadOnlyList<RestriccionTramo> activas;
            try
            {
                activas = await restricciones.ListarActivasAsync(archivo.IdInstantanea, time.GetUtcNow(), cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "AlertaGrafo: no se pudieron leer las restricciones; el grafo nuevo no se pone en servicio todavía.");
                return ResultadoRecarga.Error;
            }

            Volatile.Write(ref estado, new EstadoRuteo(cargado, activas));
            logger.LogInformation(
                "AlertaGrafo: grafo vigente cargado. IdArchivoGrafo={IdArchivoGrafo} IdInstantanea={IdInstantanea} Nodos={Nodos} Aristas={Aristas} FechaOsm={FechaOsm:o} Restricciones={Restricciones}",
                archivo.IdArchivoGrafo, archivo.IdInstantanea, cargado.Grafo.Info.NodeCount, cargado.Grafo.Info.EdgeCount, archivo.FechaInstantaneaOsm, activas.Count);
            return ResultadoRecarga.Cargado;
        }
        finally
        {
            recarga.Release();
        }
    }

    /// <summary>Rebuilds the in-memory restrictions of the loaded snapshot (after a change or on the periodic reload).</summary>
    public async Task RefrescarRestriccionesAsync(CancellationToken cancellationToken = default)
    {
        await recarga.WaitAsync(cancellationToken);
        try
        {
            if (Estado is { } actual) await RefrescarSinBloqueoAsync(actual, cancellationToken);
        }
        finally
        {
            recarga.Release();
        }
    }

    private async Task RefrescarSinBloqueoAsync(EstadoRuteo actual, CancellationToken cancellationToken)
    {
        try
        {
            var activas = await restricciones.ListarActivasAsync(actual.Grafo.Archivo.IdInstantanea, time.GetUtcNow(), cancellationToken);
            // Only replace if the graph was not swapped meanwhile (reloads are serialized by the semaphore).
            Interlocked.CompareExchange(ref estado, actual with { Restricciones = activas }, actual);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "AlertaGrafo: no se pudieron refrescar las restricciones; se mantienen las anteriores.");
        }
    }

    private GrafoCargado? Cargar(ArchivoGrafoVigente archivo)
    {
        if (options.DirectorioGrafo is null)
        {
            logger.LogError("AlertaGrafo: falta Ruteo:DirectorioGrafo; no se puede cargar IdArchivoGrafo={IdArchivoGrafo}.", archivo.IdArchivoGrafo);
            return null;
        }

        var nombre = Path.GetFileName(archivo.Ruta.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(nombre))
        {
            logger.LogError("AlertaGrafo: ArchivosGrafo.Ruta no tiene nombre de archivo. IdArchivoGrafo={IdArchivoGrafo}", archivo.IdArchivoGrafo);
            return null;
        }

        var path = Path.Combine(options.DirectorioGrafo, nombre);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogError("AlertaGrafo: no se pudo leer el archivo de grafo {Archivo} ({Error}). IdArchivoGrafo={IdArchivoGrafo}", nombre, exception.GetType().Name, archivo.IdArchivoGrafo);
            return null;
        }

        if (bytes.LongLength != archivo.TamanoBytes)
        {
            logger.LogError("AlertaGrafo: el tamaño de {Archivo} ({Bytes}) no coincide con ArchivosGrafo ({Esperado}); no se carga.", nombre, bytes.LongLength, archivo.TamanoBytes);
            return null;
        }

        var suma = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (!string.Equals(suma, archivo.Suma.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            logger.LogError("AlertaGrafo: el SHA-256 de {Archivo} no coincide con ArchivosGrafo; no se carga. IdArchivoGrafo={IdArchivoGrafo}", nombre, archivo.IdArchivoGrafo);
            return null;
        }

        try
        {
            var grafo = AlertaGraph.Load(bytes);
            return new GrafoCargado(grafo, archivo, bytes, GrafoGeometria.Leer(bytes));
        }
        catch (Exception exception) when (exception is AlertaException or InvalidDataException or DllNotFoundException or EntryPointNotFoundException)
        {
            logger.LogError(exception, "AlertaGrafo: el archivo {Archivo} no se pudo cargar como grafo; no se pone en servicio.", nombre);
            return null;
        }
    }
}

/// <summary>Loads the current graph when the API starts and then checks for a new one periodically.</summary>
internal sealed class GrafoVigenteHostedService(GrafoVigenteService grafos, RuteoOptions options, ILogger<GrafoVigenteHostedService> logger) : BackgroundService
{
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await grafos.RecargarAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "AlertaGrafo: falló la carga inicial del grafo.");
        }
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.IntervaloRecarga);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await grafos.RecargarAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "AlertaGrafo: falló la recarga periódica del grafo.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
