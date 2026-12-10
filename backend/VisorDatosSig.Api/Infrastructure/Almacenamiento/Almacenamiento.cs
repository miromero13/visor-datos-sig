using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace VisorDatosSig.Api;

/// <summary>A stored file read whole (photos are at most <see cref="IncidenteOptions.MaxFotoBytes"/>).</summary>
public sealed record ArchivoAlmacenado(byte[] Contenido, string? ContentType);

/// <summary>
/// Private file storage of the Alerta photos (T47, S25). Keys are plain file names (no folders); a provider never makes a
/// file public: files are served only through the API's authorized endpoints. See <c>backend/docs/almacenamiento.md</c>.
/// </summary>
public interface IAlmacenArchivos
{
    /// <summary>Writes a new file. The disk provider never overwrites an existing key (<see cref="IOException"/>).</summary>
    Task GuardarAsync(string clave, Stream contenido, string contentType, CancellationToken cancellationToken);
    /// <summary>The file, or null when it does not exist.</summary>
    Task<ArchivoAlmacenado?> AbrirAsync(string clave, CancellationToken cancellationToken);
    /// <summary>Size in bytes, or null when the file does not exist.</summary>
    Task<long?> TamanoAsync(string clave, CancellationToken cancellationToken);
    async Task<bool> ExisteAsync(string clave, CancellationToken cancellationToken) => await TamanoAsync(clave, cancellationToken) is not null;
    /// <summary>Deletes the file; a missing file is not an error. Any other failure propagates (retention retries it).</summary>
    Task BorrarAsync(string clave, CancellationToken cancellationToken);
    /// <summary>Keys that start with <paramref name="prefijo"/>, in ordinal order.</summary>
    IAsyncEnumerable<string> ListarAsync(string prefijo, CancellationToken cancellationToken);
    /// <summary>Cheap readiness check for <c>/healthz</c>; never throws.</summary>
    Task<bool> ListoAsync(CancellationToken cancellationToken);

    internal static void ValidarClave(string clave)
    {
        if (string.IsNullOrEmpty(clave) || clave is "." or ".." || clave.IndexOfAny(['/', '\\', ':', '\0']) >= 0)
            throw new ArgumentException("La clave del archivo no es válida.", nameof(clave));
    }
}

/// <summary>Files in one folder (the behaviour before T47): created with CreateNew and mode 0640; the folder is created on first write.</summary>
public sealed class AlmacenDisco(string raiz) : IAlmacenArchivos
{
    public string Raiz => raiz;

    public async Task GuardarAsync(string clave, Stream contenido, string contentType, CancellationToken cancellationToken)
    {
        IAlmacenArchivos.ValidarClave(clave);
        Directory.CreateDirectory(raiz);
        var fileOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        await using var stream = new FileStream(Path.Combine(raiz, clave), fileOptions);
        await contenido.CopyToAsync(stream, cancellationToken);
    }

    public async Task<ArchivoAlmacenado?> AbrirAsync(string clave, CancellationToken cancellationToken)
    {
        IAlmacenArchivos.ValidarClave(clave);
        var path = Path.Combine(raiz, clave);
        if (!File.Exists(path)) return null;
        try { return new ArchivoAlmacenado(await File.ReadAllBytesAsync(path, cancellationToken), null); }
        catch (FileNotFoundException) { return null; }
    }

    public Task<long?> TamanoAsync(string clave, CancellationToken cancellationToken)
    {
        IAlmacenArchivos.ValidarClave(clave);
        var info = new FileInfo(Path.Combine(raiz, clave));
        return Task.FromResult(info.Exists ? (long?)info.Length : null);
    }

    public Task BorrarAsync(string clave, CancellationToken cancellationToken)
    {
        IAlmacenArchivos.ValidarClave(clave);
        // As before T47: a file that cannot be deleted right now (IOException) is left for the next pass.
        try { File.Delete(Path.Combine(raiz, clave)); }
        catch (IOException) { }
        return Task.CompletedTask;
    }

    public async IAsyncEnumerable<string> ListarAsync(string prefijo, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        if (!Directory.Exists(raiz)) yield break;
        foreach (var nombre in Directory.EnumerateFiles(raiz).Select(Path.GetFileName).OfType<string>()
                     .Where(n => n.StartsWith(prefijo, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return nombre;
        }
    }

    public Task<bool> ListoAsync(CancellationToken cancellationToken) => Task.FromResult(true);
}

/// <summary>Objects of an S3-compatible bucket (Garage). Keys are <c>{prefijo}{clave}</c>; objects are private (no ACL is sent).</summary>
public sealed class AlmacenS3(IClienteS3 cliente, string bucket, string prefijo) : IAlmacenArchivos
{
    public async Task GuardarAsync(string clave, Stream contenido, string contentType, CancellationToken cancellationToken)
    {
        IAlmacenArchivos.ValidarClave(clave);
        using var buffer = new MemoryStream();
        await contenido.CopyToAsync(buffer, cancellationToken);
        await cliente.PutAsync(bucket, prefijo + clave, buffer.ToArray(), contentType, cancellationToken);
    }

    public async Task<ArchivoAlmacenado?> AbrirAsync(string clave, CancellationToken cancellationToken)
    {
        IAlmacenArchivos.ValidarClave(clave);
        return await cliente.GetAsync(bucket, prefijo + clave, cancellationToken) is { } objeto ? new ArchivoAlmacenado(objeto.Contenido, objeto.ContentType) : null;
    }

    public Task<long?> TamanoAsync(string clave, CancellationToken cancellationToken)
    {
        IAlmacenArchivos.ValidarClave(clave);
        return cliente.HeadAsync(bucket, prefijo + clave, cancellationToken);
    }

    public Task BorrarAsync(string clave, CancellationToken cancellationToken)
    {
        IAlmacenArchivos.ValidarClave(clave);
        return cliente.DeleteAsync(bucket, prefijo + clave, cancellationToken);
    }

    public async IAsyncEnumerable<string> ListarAsync(string filtro, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var claves = new List<string>();
        await foreach (var key in cliente.ListAsync(bucket, prefijo + filtro, cancellationToken))
        {
            var clave = key[prefijo.Length..];
            if (clave.Length > 0 && !clave.Contains('/')) claves.Add(clave);
        }
        foreach (var clave in claves.Order(StringComparer.Ordinal)) yield return clave;
    }

    public async Task<bool> ListoAsync(CancellationToken cancellationToken)
    {
        try { return await cliente.BucketAccesibleAsync(bucket, prefijo, cancellationToken); }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Unreachable endpoint, wrong credentials or missing bucket: not ready. No detail leaves the API.
            return false;
        }
    }
}

public enum ProveedorAlmacenamiento { Disco, S3 }

/// <summary>Bucket settings. <see cref="ToString"/> never prints the credentials.</summary>
public sealed record AlmacenamientoS3Options(string Endpoint, string Region, string Bucket, string Prefijo, string AccessKey, string SecretKey)
{
    public override string ToString() => $"S3 {{ Endpoint = {Endpoint}, Region = {Region}, Bucket = {Bucket}, Prefijo = {Prefijo} }}";
}

/// <summary>
/// <c>Almacenamiento__Proveedor</c> (<c>Disco</c>, default, or <c>S3</c>) and <c>Almacenamiento__S3__*</c> (T47, S25).
/// An empty value counts as not set (Compose passes empty defaults). Credentials may come from <c>*_FILE</c> variants.
/// </summary>
public sealed record AlmacenamientoOptions(ProveedorAlmacenamiento Proveedor, AlmacenamientoS3Options? S3)
{
    public const string RegionPorDefecto = "garage";
    public const string PrefijoPorDefecto = "alerta/";
    /// <summary>Folder of the incident and crew-execution photos inside the prefix.</summary>
    public const string CarpetaFotos = "incidentes/";

    public const string ProveedorInvalido = "Almacenamiento__Proveedor debe ser Disco o S3.";
    public const string EndpointInvalido = "Almacenamiento__S3__Endpoint debe ser una URL absoluta http o https.";

    public static (AlmacenamientoOptions? Opciones, string? Error) Leer(IConfiguration configuration)
    {
        var proveedor = configuration["Almacenamiento:Proveedor"]?.Trim();
        if (string.IsNullOrEmpty(proveedor) || proveedor.Equals("Disco", StringComparison.OrdinalIgnoreCase))
            return (new AlmacenamientoOptions(ProveedorAlmacenamiento.Disco, null), null);
        if (!proveedor.Equals("S3", StringComparison.OrdinalIgnoreCase)) return (null, ProveedorInvalido);
        var (s3, error) = LeerS3(configuration, "Almacenamiento__Proveedor=S3 necesita");
        return error is null ? (new AlmacenamientoOptions(ProveedorAlmacenamiento.S3, s3), null) : (null, error);
    }

    /// <summary>The bucket settings regardless of the provider (the migration command uses them before switching).</summary>
    public static (AlmacenamientoS3Options? S3, string? Error) LeerS3(IConfiguration configuration, string encabezado)
    {
        string? Valor(string clave) => configuration["Almacenamiento:S3:" + clave] is { } v && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        string? error = null;
        string? Credencial(string clave)
        {
            if (Valor(clave + "_FILE") is { } archivo)
            {
                try { return File.ReadAllText(archivo).TrimEnd('\r', '\n') is { Length: > 0 } leido ? leido : null; }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    error ??= $"No se pudo leer el archivo indicado en Almacenamiento__S3__{clave}_FILE.";
                    return null;
                }
            }
            return Valor(clave);
        }

        var endpoint = Valor("Endpoint");
        var bucket = Valor("Bucket");
        var accessKey = Credencial("AccessKey");
        var secretKey = Credencial("SecretKey");
        if (error is not null) return (null, error);
        var faltan = new List<string>();
        if (endpoint is null) faltan.Add("Almacenamiento__S3__Endpoint");
        if (bucket is null) faltan.Add("Almacenamiento__S3__Bucket");
        if (accessKey is null) faltan.Add("Almacenamiento__S3__AccessKey");
        if (secretKey is null) faltan.Add("Almacenamiento__S3__SecretKey");
        if (faltan.Count > 0) return (null, $"{encabezado} la configuración completa del bucket. Faltan: {string.Join(", ", faltan)}.");
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return (null, EndpointInvalido);
        return (new AlmacenamientoS3Options(endpoint!, Valor("Region") ?? RegionPorDefecto, bucket!, Valor("Prefijo") ?? PrefijoPorDefecto, accessKey!, secretKey!), null);
    }

    /// <summary>API startup: false (exit 1) with one fixed line on <paramref name="error"/> for an invalid configuration.</summary>
    public static async Task<bool> ValidarInicioAsync(IConfiguration configuration, TextWriter error)
    {
        if (Leer(configuration).Error is not { } problema) return true;
        await error.WriteLineAsync(problema);
        return false;
    }
}

public static class AlmacenamientoServiceCollectionExtensions
{
    /// <summary>
    /// The photo store of incidents and crew executions: the folder <c>Incidentes__FotosPath</c> (default
    /// <c>{ContentRoot}/uploads/incidentes</c>) or the bucket under <c>{Prefijo}incidentes/</c>. Idempotent.
    /// </summary>
    public static IServiceCollection AddAlmacenamientoFotos(this IServiceCollection services, IConfiguration configuration)
    {
        var (opciones, error) = AlmacenamientoOptions.Leer(configuration);
        services.TryAddSingleton<IClienteS3>(_ => opciones?.S3 is { } s3 ? new ClienteS3Aws(s3) : throw new InvalidOperationException(error ?? "Almacenamiento__Proveedor no es S3."));
        services.TryAddSingleton<IAlmacenArchivos>(sp =>
        {
            if (opciones is null) throw new InvalidOperationException(error);
            if (opciones.S3 is { } s3) return new AlmacenS3(sp.GetRequiredService<IClienteS3>(), s3.Bucket, s3.Prefijo + AlmacenamientoOptions.CarpetaFotos);
            return new AlmacenDisco(RaizFotosDisco(sp.GetRequiredService<IncidenteOptions>(), sp.GetRequiredService<IWebHostEnvironment>().ContentRootPath));
        });
        services.TryAddSingleton<IncidenteFotoStore>();
        return services;
    }

    public static string RaizFotosDisco(IncidenteOptions options, string contentRoot) =>
        options.FotosPath ?? Path.Combine(contentRoot, "uploads", "incidentes");
}

public sealed record ResultadoMigracion(int Copiadas, int YaEstaban, int Fallidas, int Ignorados);

/// <summary>
/// <c>--migrar-archivos-a-s3</c> (T47): copies the photos of the disk folder to the bucket. Idempotent: a key already in
/// the bucket with the same size is skipped; every copy is verified by size. Disk files are never deleted. Prints counts only.
/// </summary>
public static class MigracionFotosS3
{
    public const string Comando = "--migrar-archivos-a-s3";

    public static async Task<ResultadoMigracion> MigrarAsync(IAlmacenArchivos origen, IAlmacenArchivos destino, CancellationToken cancellationToken)
    {
        int copiadas = 0, yaEstaban = 0, fallidas = 0, ignorados = 0;
        await foreach (var clave in origen.ListarAsync("", cancellationToken))
        {
            if (!IncidenteFotoStore.EsClave(clave)) { ignorados++; continue; }
            var archivo = await origen.AbrirAsync(clave, cancellationToken);
            if (archivo is null) continue; // deleted meanwhile (retention)
            long tamano = archivo.Contenido.Length;
            if (await destino.TamanoAsync(clave, cancellationToken) == tamano) { yaEstaban++; continue; }
            var tipo = EvidenceImage.Detect(archivo.Contenido.AsSpan(0, Math.Min(12, archivo.Contenido.Length))) is { } kind
                ? EvidenceImage.ContentType(kind) : "application/octet-stream";
            await destino.GuardarAsync(clave, new MemoryStream(archivo.Contenido), tipo, cancellationToken);
            if (await destino.TamanoAsync(clave, cancellationToken) == tamano) copiadas++;
            else fallidas++;
        }
        return new ResultadoMigracion(copiadas, yaEstaban, fallidas, ignorados);
    }

    /// <returns>0 when every photo is in the bucket, 1 otherwise.</returns>
    public static async Task<int> RunAsync(IConfiguration configuration, string contentRoot, TextWriter salida, TextWriter error, Func<AlmacenamientoS3Options, IClienteS3>? crearCliente = null, CancellationToken cancellationToken = default)
    {
        var (s3, problema) = AlmacenamientoOptions.LeerS3(configuration, "La migración necesita");
        if (s3 is null)
        {
            await error.WriteLineAsync(problema);
            return 1;
        }
        try
        {
            var cliente = (crearCliente ?? (o => new ClienteS3Aws(o)))(s3);
            var origen = new AlmacenDisco(AlmacenamientoServiceCollectionExtensions.RaizFotosDisco(IncidenteOptions.From(configuration), contentRoot));
            var resultado = await MigrarAsync(origen, new AlmacenS3(cliente, s3.Bucket, s3.Prefijo + AlmacenamientoOptions.CarpetaFotos), cancellationToken);
            await salida.WriteLineAsync($"Migración de fotos a S3: {resultado.Copiadas} copiadas, {resultado.YaEstaban} ya estaban, {resultado.Fallidas} fallidas, {resultado.Ignorados} ignorados.");
            return resultado.Fallidas == 0 ? 0 : 1;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The exception type only: messages of the SDK may carry the endpoint or the access key id.
            await error.WriteLineAsync($"La migración de fotos a S3 falló ({exception.GetType().Name}).");
            return 1;
        }
    }
}
