using System.Text.RegularExpressions;

namespace VisorDatosSig.Api;

public sealed record StoredEvidence(string Path, string ContentType);

/// <summary>
/// Evidence photos live in a private directory (<c>Evidence:StoragePath</c>, default <c>{ContentRoot}/uploads/evidencias</c>,
/// the existing <c>sig-evidence-data</c> volume). Nothing serves that directory statically; downloads go through
/// <c>GET /api/evidencias/{fileName}</c>, which requires a session.
/// </summary>
public sealed partial class EvidenceStore(IConfiguration configuration, IWebHostEnvironment environment)
{
    public string Root => configuration["Evidence:StoragePath"] is { Length: > 0 } configured
        ? configured
        : Path.Combine(environment.ContentRootPath, "uploads", "evidencias");

    // Legacy rows may carry any extension; the content signature decides whether they are served.
    [GeneratedRegex(@"^evidencia_\d+_[0-9a-f]{32}(\.[A-Za-z0-9]{1,10})?$")]
    private static partial Regex FileNamePattern();

    public async Task<string> SaveAsync(int idAsignacionDetalle, SanitizedEvidenceImage image, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Root);
        var fileName = $"evidencia_{idAsignacionDetalle}_{Guid.NewGuid():N}{image.Extension}";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        await using (var stream = new FileStream(Path.Combine(Root, fileName), options))
            await stream.WriteAsync(image.Content, cancellationToken);
        return EvidenceUrls.AuthorizedPrefix + fileName;
    }

    public void Delete(string url)
    {
        var fileName = url.StartsWith(EvidenceUrls.AuthorizedPrefix, StringComparison.Ordinal) ? url[EvidenceUrls.AuthorizedPrefix.Length..] : "";
        if (FileNamePattern().IsMatch(fileName)) File.Delete(Path.Combine(Root, fileName));
    }

    public StoredEvidence? Find(string fileName)
    {
        if (!FileNamePattern().IsMatch(fileName)) return null;
        var path = Path.Combine(Root, fileName);
        if (!File.Exists(path)) return null;
        Span<byte> header = stackalloc byte[12];
        int read;
        using (var stream = File.OpenRead(path)) read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        return EvidenceImage.Detect(header[..read]) is { } kind ? new StoredEvidence(path, EvidenceImage.ContentType(kind)) : null;
    }
}
