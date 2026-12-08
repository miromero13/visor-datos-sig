using System.Buffers.Binary;
using System.Text;

namespace VisorDatosSig.Api;

public enum EvidenceImageKind { Jpeg, Png, WebP }

public sealed record SanitizedEvidenceImage(EvidenceImageKind Kind, byte[] Content)
{
    public string Extension => Kind switch { EvidenceImageKind.Jpeg => ".jpg", EvidenceImageKind.Png => ".png", _ => ".webp" };
    public string ContentType => EvidenceImage.ContentType(Kind);
}

/// <summary>
/// Accepts only JPEG, PNG and WebP, recognised by their container structure (never by file name or declared type),
/// and rewrites them without metadata: EXIF (including GPS and device data), XMP, comments and text chunks.
/// JPEG keeps only the EXIF orientation, re-emitted as a minimal EXIF block, so photos are not displayed rotated.
/// </summary>
public static class EvidenceImage
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly HashSet<string> PngMetadataChunks = ["tEXt", "zTXt", "iTXt", "eXIf", "tIME"];

    public static string ContentType(EvidenceImageKind kind) => kind switch
    {
        EvidenceImageKind.Jpeg => "image/jpeg",
        EvidenceImageKind.Png => "image/png",
        _ => "image/webp"
    };

    /// <summary>Signature-only detection, used to serve stored files with the type of their actual content.</summary>
    public static EvidenceImageKind? Detect(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF) return EvidenceImageKind.Jpeg;
        if (header.StartsWith(PngSignature)) return EvidenceImageKind.Png;
        if (header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8)) return EvidenceImageKind.WebP;
        return null;
    }

    public static SanitizedEvidenceImage? Sanitize(byte[] content)
    {
        var bytes = (ReadOnlySpan<byte>)content;
        byte[]? clean = Detect(bytes) switch
        {
            EvidenceImageKind.Jpeg => StripJpeg(bytes, out _),
            EvidenceImageKind.Png => StripPng(bytes),
            EvidenceImageKind.WebP => StripWebP(bytes),
            _ => null
        };
        var kind = Detect(bytes);
        return clean is null || kind is null ? null : new SanitizedEvidenceImage(kind.Value, clean);
    }

    public static ushort? JpegOrientation(byte[] jpeg)
    {
        StripJpeg(jpeg, out var orientation);
        return orientation;
    }

    private static bool IsStandalone(byte marker) => marker == 0x01 || marker is >= 0xD0 and <= 0xD7;
    private static bool IsFrame(byte marker) => marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC);

    private static bool KeepJpegSegment(byte marker, ReadOnlySpan<byte> payload)
    {
        if (marker == 0xFE) return false; // COM
        if (marker is < 0xE0 or > 0xEF) return true; // tables, frame and scan headers
        return marker switch
        {
            0xE0 => payload.StartsWith("JFIF\0"u8) || payload.StartsWith("JFXX\0"u8),
            0xE2 => payload.StartsWith("ICC_PROFILE\0"u8), // colour profile, no personal data
            0xEE => payload.StartsWith("Adobe"u8), // colour transform needed to decode some JPEGs
            _ => false // EXIF, XMP, maker notes and any other application data
        };
    }

    private static byte[]? StripJpeg(ReadOnlySpan<byte> c, out ushort? orientation)
    {
        orientation = null;
        if (c.Length < 4 || c[0] != 0xFF || c[1] != 0xD8) return null;
        var output = new List<byte>(c.Length) { 0xFF, 0xD8 };
        var exifInsertAt = 2;
        var pos = 2;
        var sawFrame = false;
        var sawScan = false;
        var inScan = false;
        while (pos < c.Length)
        {
            if (inScan)
            {
                var start = pos;
                while (pos < c.Length)
                {
                    if (c[pos] != 0xFF) { pos++; continue; }
                    if (pos + 1 >= c.Length) return null;
                    var next = c[pos + 1];
                    if (next == 0x00 || IsStandalone(next)) { pos += 2; continue; }
                    if (next == 0xFF) { pos++; continue; }
                    break;
                }
                if (pos >= c.Length) return null;
                output.AddRange(c[start..pos]);
                inScan = false;
            }

            if (pos + 1 >= c.Length || c[pos] != 0xFF) return null;
            while (pos + 1 < c.Length && c[pos + 1] == 0xFF) pos++; // fill bytes
            if (pos + 1 >= c.Length) return null;
            var marker = c[pos + 1];
            if (marker == 0xD9)
            {
                if (!sawFrame || !sawScan) return null;
                output.Add(0xFF);
                output.Add(0xD9);
                if (orientation is { } o and not 1) output.InsertRange(exifInsertAt, MinimalExif(o));
                return [.. output]; // anything appended after EOI is dropped
            }
            if (marker == 0xD8 || marker == 0x00) return null;
            if (IsStandalone(marker)) { output.Add(0xFF); output.Add(marker); pos += 2; continue; }
            if (pos + 4 > c.Length) return null;
            int length = BinaryPrimitives.ReadUInt16BigEndian(c[(pos + 2)..]);
            if (length < 2 || pos + 2 + length > c.Length) return null;
            var payload = c[(pos + 4)..(pos + 2 + length)];
            if (marker == 0xE1 && payload.StartsWith("Exif\0\0"u8) && orientation is null) orientation = ReadOrientation(payload[6..]);
            if (IsFrame(marker)) sawFrame = true;
            if (KeepJpegSegment(marker, payload))
            {
                output.AddRange(c[pos..(pos + 2 + length)]);
                if (marker == 0xE0 && exifInsertAt == 2 && output.Count == 4 + length) exifInsertAt = output.Count;
            }
            if (marker == 0xDA) { sawScan = true; inScan = true; }
            pos += 2 + length;
        }
        return null; // no end-of-image marker
    }

    private static ushort? ReadOrientation(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8) return null;
        bool little;
        if (tiff[0] == (byte)'I' && tiff[1] == (byte)'I') little = true;
        else if (tiff[0] == (byte)'M' && tiff[1] == (byte)'M') little = false;
        else return null;
        ushort U16(ReadOnlySpan<byte> s) => little ? BinaryPrimitives.ReadUInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16BigEndian(s);
        uint U32(ReadOnlySpan<byte> s) => little ? BinaryPrimitives.ReadUInt32LittleEndian(s) : BinaryPrimitives.ReadUInt32BigEndian(s);
        if (U16(tiff[2..]) != 42) return null;
        var ifd = U32(tiff[4..]);
        if (ifd > (uint)tiff.Length - 2) return null;
        int count = U16(tiff[(int)ifd..]);
        for (var i = 0; i < count; i++)
        {
            var entry = (int)ifd + 2 + i * 12;
            if (entry + 12 > tiff.Length) return null;
            if (U16(tiff[entry..]) != 0x0112 || U16(tiff[(entry + 2)..]) != 3) continue;
            var value = U16(tiff[(entry + 8)..]);
            return value is >= 1 and <= 8 ? value : null;
        }
        return null;
    }

    private static byte[] MinimalExif(ushort orientation)
    {
        byte[] payload =
        [
            .. "Exif\0\0"u8,
            (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, // big-endian TIFF header, IFD0 at offset 8
            0, 1, // one entry
            0x01, 0x12, 0, 3, 0, 0, 0, 1, (byte)(orientation >> 8), (byte)orientation, 0, 0, // Orientation SHORT
            0, 0, 0, 0 // no next IFD
        ];
        var length = payload.Length + 2;
        return [0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. payload];
    }

    private static byte[]? StripPng(ReadOnlySpan<byte> c)
    {
        var output = new List<byte>(c.Length);
        output.AddRange(PngSignature);
        var pos = PngSignature.Length;
        var first = true;
        var sawData = false;
        while (pos + 12 <= c.Length)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(c[pos..]);
            if (length > (uint)(c.Length - pos - 12)) return null;
            var typeBytes = c[(pos + 4)..(pos + 8)];
            foreach (var b in typeBytes) if (b is not ((>= (byte)'A' and <= (byte)'Z') or (>= (byte)'a' and <= (byte)'z'))) return null;
            var type = Encoding.ASCII.GetString(typeBytes);
            if (first && type != "IHDR") return null;
            first = false;
            var total = 12 + (int)length;
            if (type == "IDAT") sawData = true;
            if (!PngMetadataChunks.Contains(type)) output.AddRange(c[pos..(pos + total)]);
            pos += total;
            if (type == "IEND") return sawData ? [.. output] : null; // anything appended after IEND is dropped
        }
        return null;
    }

    private static byte[]? StripWebP(ReadOnlySpan<byte> c)
    {
        if (c.Length < 20) return null;
        var riffSize = BinaryPrimitives.ReadUInt32LittleEndian(c[4..]);
        if (riffSize < 4 || riffSize > (uint)(c.Length - 8)) return null;
        var end = 8 + (int)riffSize;
        var chunks = new List<byte>(end);
        var pos = 12;
        var vp8x = -1;
        var sawImage = false;
        while (pos + 8 <= end)
        {
            var fourCc = Encoding.ASCII.GetString(c[pos..(pos + 4)]);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(c[(pos + 4)..]);
            if (size > (uint)(end - pos - 8)) return null;
            var padded = (int)size + (int)(size & 1);
            var chunkEnd = Math.Min(end, pos + 8 + padded);
            if (fourCc is not ("EXIF" or "XMP "))
            {
                if (fourCc == "VP8X") { if (size < 10) return null; vp8x = chunks.Count; }
                if (fourCc is "VP8 " or "VP8L" or "ANMF") sawImage = true;
                chunks.AddRange(c[pos..chunkEnd]);
                if (padded > size && chunkEnd - pos - 8 == size) chunks.Add(0);
            }
            pos += 8 + padded;
        }
        if (!sawImage) return null;
        if (vp8x >= 0) chunks[vp8x + 8] &= unchecked((byte)~(0x08 | 0x04)); // clear EXIF and XMP presence flags
        var output = new byte[12 + chunks.Count];
        "RIFF"u8.CopyTo(output);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(4), (uint)(4 + chunks.Count));
        "WEBP"u8.CopyTo(output.AsSpan(8));
        chunks.CopyTo(output, 12);
        return output;
    }
}

public static class EvidenceUrls
{
    public const string AuthorizedPrefix = "/api/evidencias/";
    private const string LegacyPrefix = "/uploads/evidencias/";

    /// <summary>Rows saved before the static <c>/uploads</c> path was removed keep working through the authorized endpoint.</summary>
    public static string? ToAuthorized(string? storedUrl) =>
        storedUrl is not null && storedUrl.StartsWith(LegacyPrefix, StringComparison.Ordinal)
            ? AuthorizedPrefix + storedUrl[LegacyPrefix.Length..]
            : storedUrl;
}
