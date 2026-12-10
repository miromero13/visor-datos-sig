using System.Text.RegularExpressions;

namespace VisorDatosSig.Api;

/// <summary>A stored photo with the content type of its actual bytes.</summary>
public sealed record FotoLeida(byte[] Contenido, string ContentType);

/// <summary>
/// Private storage of incident photos (D14, §14; PT-19) through <see cref="IAlmacenArchivos"/> (T47): the folder
/// <c>Incidentes:FotosPath</c> (default <c>{ContentRoot}/uploads/incidentes</c>, inside the existing <c>/app/uploads</c>
/// volume) or, with <c>Almacenamiento__Proveedor=S3</c>, the bucket under <c>{Prefijo}incidentes/</c>. Nothing serves
/// them publicly; only <c>GET /api/incidentes/{id}/foto</c> (Validador, Cuadrilla, Administrador) reads them. Photos
/// arrive already rewritten without metadata by <see cref="EvidenceImage.Sanitize"/> (S2); disk files are created 0640.
/// Crew execution photos (Etapa 7) live in the same place with the prefix <c>ejecucion_</c> and are served only by
/// <c>GET /api/cuadrillas/ejecuciones/{id}/foto</c>.
/// </summary>
public sealed partial class IncidenteFotoStore(IAlmacenArchivos almacen)
{
    /// <summary>Prefix of incident report photos.</summary>
    public const string PrefijoIncidente = "incidente";
    /// <summary>Prefix of crew execution photos (Etapa 7).</summary>
    public const string PrefijoEjecucion = "ejecucion";

    [GeneratedRegex(@"^(incidente|ejecucion)_[0-9a-f]{32}_[0-9a-f]{32}\.(jpg|png|webp)$")]
    private static partial Regex ClavePattern();

    /// <summary>True for a key this store writes (used by the migration command).</summary>
    public static bool EsClave(string clave) => ClavePattern().IsMatch(clave);

    /// <summary>Writes the photo and returns its key (<c>FotoClave</c>), a file name only.</summary>
    /// <param name="id">The incident (or, with <see cref="PrefijoEjecucion"/>, the execution) the photo belongs to.</param>
    public async Task<string> GuardarAsync(Guid id, SanitizedEvidenceImage image, CancellationToken cancellationToken, string prefijo = PrefijoIncidente)
    {
        if (prefijo is not (PrefijoIncidente or PrefijoEjecucion)) throw new ArgumentOutOfRangeException(nameof(prefijo));
        var clave = $"{prefijo}_{id:N}_{Guid.NewGuid():N}{image.Extension}";
        await almacen.GuardarAsync(clave, new MemoryStream(image.Content, writable: false), image.ContentType, cancellationToken);
        return clave;
    }

    /// <summary>Deletes the photo; a missing one is not an error. A storage failure propagates (retention retries it).</summary>
    public Task BorrarAsync(string clave, CancellationToken cancellationToken) =>
        EsClave(clave) ? almacen.BorrarAsync(clave, cancellationToken) : Task.CompletedTask;

    /// <summary>Cleanup of a photo whose report or execution was not stored: never throws, so the original outcome stands.</summary>
    public async Task BorrarEnSilencioAsync(string clave)
    {
        try { await BorrarAsync(clave, CancellationToken.None); }
        catch (Exception) { }
    }

    /// <summary>The stored photo with the content type of its actual bytes, or null.</summary>
    public async Task<FotoLeida?> BuscarAsync(string clave, CancellationToken cancellationToken)
    {
        if (!EsClave(clave)) return null;
        if (await almacen.AbrirAsync(clave, cancellationToken) is not { } archivo) return null;
        var header = archivo.Contenido.AsSpan(0, Math.Min(12, archivo.Contenido.Length));
        return EvidenceImage.Detect(header) is { } kind ? new FotoLeida(archivo.Contenido, EvidenceImage.ContentType(kind)) : null;
    }
}
