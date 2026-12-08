using System.Buffers.Binary;
using System.Text;
using Xunit;

namespace VisorDatosSig.Api.Tests;

public sealed class EvidenceImageTests
{
    public static TheoryData<string, byte[]> Rejected => new()
    {
        { "html", Encoding.UTF8.GetBytes("<!DOCTYPE html><html><script>alert(1)</script></html>") },
        { "svg", Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"/>") },
        { "gif", Encoding.ASCII.GetBytes("GIF89a\x01\x00\x01\x00") },
        { "empty", [] },
        { "truncated jpeg", [0xFF, 0xD8, 0xFF, 0xE0, 0x00] },
        { "png signature only", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A] },
        { "riff without webp", [.. "RIFF"u8, 4, 0, 0, 0, .. "WAVE"u8] },
    };

    [Theory]
    [MemberData(nameof(Rejected))]
    public void Rejects_content_that_is_not_jpeg_png_or_webp(string _, byte[] content) =>
        Assert.Null(EvidenceImage.Sanitize(content));

    [Fact]
    public void Jpeg_loses_exif_xmp_and_comments_but_keeps_orientation_and_image_data()
    {
        var original = TestImages.Jpeg(orientation: 6);
        var result = EvidenceImage.Sanitize(original);

        Assert.NotNull(result);
        Assert.Equal(EvidenceImageKind.Jpeg, result.Kind);
        Assert.False(TestImages.Contains(result.Content, TestImages.GpsMarker));
        Assert.False(TestImages.Contains(result.Content, TestImages.XmpMarker));
        Assert.False(TestImages.Contains(result.Content, TestImages.CommentMarker));
        Assert.Equal((ushort)6, EvidenceImage.JpegOrientation(result.Content));
        var scan = new byte[] { 0xAB, 0xCD, 0xFF, 0x00, 0x12, 0xFF, 0xD9 };
        Assert.True(result.Content.AsSpan().EndsWith(scan));
        Assert.True(result.Content.AsSpan().StartsWith(new byte[] { 0xFF, 0xD8 }));
    }

    [Fact]
    public void Jpeg_without_orientation_gets_no_exif_segment()
    {
        var result = EvidenceImage.Sanitize(TestImages.Jpeg(orientation: null));
        Assert.NotNull(result);
        Assert.False(TestImages.Contains(result.Content, "Exif"));
        Assert.Null(EvidenceImage.JpegOrientation(result.Content));
    }

    [Fact]
    public void Png_loses_text_and_exif_chunks_and_keeps_critical_chunks()
    {
        var result = EvidenceImage.Sanitize(TestImages.Png());
        Assert.NotNull(result);
        Assert.Equal(EvidenceImageKind.Png, result.Kind);
        Assert.False(TestImages.Contains(result.Content, TestImages.CommentMarker));
        Assert.False(TestImages.Contains(result.Content, TestImages.XmpMarker));
        Assert.False(TestImages.Contains(result.Content, TestImages.GpsMarker));
        Assert.Equal(TestImages.Png(metadata: false), result.Content);
    }

    [Fact]
    public void WebP_loses_exif_and_xmp_chunks_and_updates_header_flags_and_size()
    {
        var result = EvidenceImage.Sanitize(TestImages.WebP());
        Assert.NotNull(result);
        Assert.Equal(EvidenceImageKind.WebP, result.Kind);
        Assert.False(TestImages.Contains(result.Content, TestImages.XmpMarker));
        Assert.False(TestImages.Contains(result.Content, TestImages.GpsMarker));
        Assert.Equal(TestImages.WebP(metadata: false), result.Content);
        Assert.Equal((uint)(result.Content.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(result.Content.AsSpan(4)));
    }

    [Theory]
    [InlineData("/uploads/evidencias/evidencia_5_0123456789abcdef0123456789abcdef.jpg", "/api/evidencias/evidencia_5_0123456789abcdef0123456789abcdef.jpg")]
    [InlineData("/api/evidencias/evidencia_5_0123456789abcdef0123456789abcdef.png", "/api/evidencias/evidencia_5_0123456789abcdef0123456789abcdef.png")]
    [InlineData(null, null)]
    public void Stored_urls_are_exposed_through_the_authorized_endpoint(string? stored, string? expected) =>
        Assert.Equal(expected, EvidenceUrls.ToAuthorized(stored));
}
