using System.Text.RegularExpressions;

namespace VisorDatosSig.Api;

/// <summary>
/// Private storage of incident photos (D14, §14; PT-19): <c>Incidentes:FotosPath</c>, default
/// <c>{ContentRoot}/uploads/incidentes</c> (inside the existing <c>/app/uploads</c> volume). Nothing serves the folder
/// statically; only <c>GET /api/incidentes/{id}/foto</c> (Validador, Cuadrilla, Administrador) reads it. Photos arrive
/// already rewritten without metadata by <see cref="EvidenceImage.Sanitize"/> (S2); files are created 0640. Crew execution
/// photos (Etapa 7) live in the same folder with the prefix <c>ejecucion_</c> and are served only by
/// <c>GET /api/cuadrillas/ejecuciones/{id}/foto</c>.
/// </summary>
public sealed partial class IncidenteFotoStore(IncidenteOptions options, IWebHostEnvironment environment)
{
    public string Root => options.FotosPath ?? Path.Combine(environment.ContentRootPath, "uploads", "incidentes");

    /// <summary>Prefix of incident report photos.</summary>
    public const string PrefijoIncidente = "incidente";
    /// <summary>Prefix of crew execution photos (Etapa 7).</summary>
    public const string PrefijoEjecucion = "ejecucion";

    [GeneratedRegex(@"^(incidente|ejecucion)_[0-9a-f]{32}_[0-9a-f]{32}\.(jpg|png|webp)$")]
    private static partial Regex ClavePattern();

    /// <summary>Writes the photo and returns its key (<c>FotoClave</c>), a file name only.</summary>
    /// <param name="id">The incident (or, with <see cref="PrefijoEjecucion"/>, the execution) the photo belongs to.</param>
    public async Task<string> GuardarAsync(Guid id, SanitizedEvidenceImage image, CancellationToken cancellationToken, string prefijo = PrefijoIncidente)
    {
        if (prefijo is not (PrefijoIncidente or PrefijoEjecucion)) throw new ArgumentOutOfRangeException(nameof(prefijo));
        Directory.CreateDirectory(Root);
        var clave = $"{prefijo}_{id:N}_{Guid.NewGuid():N}{image.Extension}";
        var fileOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        await using (var stream = new FileStream(Path.Combine(Root, clave), fileOptions))
            await stream.WriteAsync(image.Content, cancellationToken);
        return clave;
    }

    public void Borrar(string clave)
    {
        if (!ClavePattern().IsMatch(clave)) return;
        try { File.Delete(Path.Combine(Root, clave)); }
        catch (IOException) { }
    }

    /// <summary>The stored photo with the content type of its actual bytes, or null.</summary>
    public StoredEvidence? Buscar(string clave)
    {
        if (!ClavePattern().IsMatch(clave)) return null;
        var path = Path.Combine(Root, clave);
        if (!File.Exists(path)) return null;
        Span<byte> header = stackalloc byte[12];
        int read;
        using (var stream = File.OpenRead(path)) read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        return EvidenceImage.Detect(header[..read]) is { } kind ? new StoredEvidence(path, EvidenceImage.ContentType(kind)) : null;
    }
}
