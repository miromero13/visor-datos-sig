using System.Buffers.Binary;
using System.Text;

namespace VisorDatosSig.Api.Tests;

/// <summary>Synthetic, structurally valid image containers carrying identifiable metadata.</summary>
internal static class TestImages
{
    public const string GpsMarker = "GPS-SECRET-17.7833S";
    public const string XmpMarker = "SECRET-XMP-DEVICE";
    public const string CommentMarker = "SECRET-COMMENT";

    public static byte[] Jpeg(ushort? orientation = 6, bool metadata = true)
    {
        var bytes = new List<byte> { 0xFF, 0xD8 };
        Segment(bytes, 0xE0, [.. "JFIF\0"u8, 1, 1, 0, 0, 1, 0, 1, 0, 0]);
        if (metadata)
        {
            Segment(bytes, 0xE1, [.. "Exif\0\0"u8, .. Tiff(orientation)]);
            Segment(bytes, 0xE1, [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. Encoding.ASCII.GetBytes($"<x:xmpmeta>{XmpMarker}</x:xmpmeta>")]);
            Segment(bytes, 0xFE, Encoding.ASCII.GetBytes(CommentMarker));
        }
        Segment(bytes, 0xDB, [0, .. Enumerable.Repeat((byte)1, 64)]);
        Segment(bytes, 0xC0, [8, 0, 1, 0, 1, 1, 1, 0x11, 0]);
        Segment(bytes, 0xDA, [1, 1, 0, 0, 0x3F, 0]);
        bytes.AddRange(new byte[] { 0xAB, 0xCD, 0xFF, 0x00, 0x12, 0xFF, 0xD9 });
        return [.. bytes];
    }

    private static byte[] Tiff(ushort? orientation)
    {
        // Big-endian TIFF: IFD0 = [Orientation?, GPSInfo pointer]; GPS IFD = [GPSLatitudeRef]; then a GPS marker payload.
        var entries = new List<(ushort Tag, ushort Type, uint Count, uint Value)>();
        if (orientation is { } o) entries.Add((0x0112, 3, 1, (uint)o << 16));
        var ifd0Size = 2 + entries.Count * 12 + 12 + 4;
        var gpsOffset = (uint)(8 + ifd0Size);
        entries.Add((0x8825, 4, 1, gpsOffset));
        var tiff = new List<byte> { (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8 };
        void U16(ushort v) { tiff.Add((byte)(v >> 8)); tiff.Add((byte)v); }
        void U32(uint v) { U16((ushort)(v >> 16)); U16((ushort)v); }
        U16((ushort)entries.Count);
        foreach (var e in entries) { U16(e.Tag); U16(e.Type); U32(e.Count); U32(e.Value); }
        U32(0);
        U16(1); U16(0x0001); U16(2); U32(2); U32(((uint)'S' << 24)); U32(0);
        tiff.AddRange(Encoding.ASCII.GetBytes(GpsMarker));
        return [.. tiff];
    }

    private static void Segment(List<byte> bytes, byte marker, byte[] payload)
    {
        bytes.Add(0xFF); bytes.Add(marker);
        var length = payload.Length + 2;
        bytes.Add((byte)(length >> 8)); bytes.Add((byte)length);
        bytes.AddRange(payload);
    }

    public static byte[] Png(bool metadata = true)
    {
        var bytes = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        Chunk(bytes, "IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 2, 0, 0, 0]);
        if (metadata)
        {
            Chunk(bytes, "tEXt", [.. "Comment\0"u8, .. Encoding.ASCII.GetBytes(CommentMarker)]);
            Chunk(bytes, "eXIf", Tiff(1));
            Chunk(bytes, "iTXt", [.. "XML:com.adobe.xmp\0\0\0\0\0"u8, .. Encoding.ASCII.GetBytes(XmpMarker)]);
        }
        Chunk(bytes, "IDAT", [0x78, 0x9C, 0x63, 0xF8, 0xCF, 0xC0, 0x00, 0x00, 0x03, 0x01, 0x01, 0x00]);
        Chunk(bytes, "IEND", []);
        return [.. bytes];
    }

    private static void Chunk(List<byte> bytes, string type, byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        bytes.AddRange(length);
        var typed = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        bytes.AddRange(typed);
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typed));
        bytes.AddRange(crc);
    }

    public static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return crc ^ 0xFFFFFFFFu;
    }

    public static byte[] WebP(bool metadata = true)
    {
        var chunks = new List<byte>();
        byte flags = metadata ? (byte)(0x08 | 0x04) : (byte)0;
        RiffChunk(chunks, "VP8X", [flags, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        RiffChunk(chunks, "VP8 ", [0x30, 0x01, 0x00, 0x9D, 0x01, 0x2A, 0x01, 0x00, 0x01, 0x00, 0x00]);
        if (metadata)
        {
            RiffChunk(chunks, "EXIF", Tiff(1));
            RiffChunk(chunks, "XMP ", Encoding.ASCII.GetBytes(XmpMarker));
        }
        var header = new List<byte>();
        header.AddRange("RIFF"u8.ToArray());
        var size = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)(4 + chunks.Count));
        header.AddRange(size);
        header.AddRange("WEBP"u8.ToArray());
        return [.. header, .. chunks];
    }

    private static void RiffChunk(List<byte> bytes, string fourCc, byte[] data)
    {
        bytes.AddRange(Encoding.ASCII.GetBytes(fourCc));
        var size = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)data.Length);
        bytes.AddRange(size);
        bytes.AddRange(data);
        if (data.Length % 2 == 1) bytes.Add(0);
    }

    public static bool Contains(byte[] haystack, string needle) =>
        haystack.AsSpan().IndexOf(Encoding.ASCII.GetBytes(needle)) >= 0;
}
