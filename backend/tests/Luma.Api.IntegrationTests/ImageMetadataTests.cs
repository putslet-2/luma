using System.Buffers.Binary;
using Luma.Infrastructure.Photos;

namespace Luma.Api.IntegrationTests;

public class ImageMetadataTests
{
    [Fact]
    public void Jpeg_DropsExifIptcAndComments_KeepsColourAndPixels()
    {
        var stripped = ImageMetadata.Strip(TestImages.Jpeg(), "image/jpeg");
        Assert.False(TestImages.Contains(stripped, "GPSLatitude"));
        Assert.False(TestImages.Contains(stripped, "Exif"));
        Assert.True(TestImages.Contains(stripped, "JFIF"));
        Assert.True(TestImages.Contains(stripped, "ICC_PROFILE"));
        Assert.True(TestImages.Contains(stripped, "PIXELDATA"));
        Assert.Equal("image/jpeg", ImageSniffer.DetectMediaType(stripped));
        Assert.Equal(TestImages.Jpeg(withMetadata: false), stripped);
    }

    [Fact]
    public void Png_DropsTextAndExifChunks_RemainingChunksStayValid()
    {
        var stripped = ImageMetadata.Strip(TestImages.Png(), "image/png");
        Assert.False(TestImages.Contains(stripped, "GPSLatitude"));
        Assert.Equal(TestImages.Png(withMetadata: false), stripped);
        // every remaining chunk still has a correct CRC
        for (var i = 8; i < stripped.Length;)
        {
            var len = (int)BinaryPrimitives.ReadUInt32BigEndian(stripped.AsSpan(i));
            var crc = BinaryPrimitives.ReadUInt32BigEndian(stripped.AsSpan(i + 8 + len));
            Assert.Equal(TestImages.Crc32(stripped[(i + 4)..(i + 8 + len)]), crc);
            i += 12 + len;
        }
    }

    [Fact]
    public void Webp_DropsExifAndXmp_ClearsFlags_FixesRiffSize()
    {
        var stripped = ImageMetadata.Strip(TestImages.Webp(), "image/webp");
        Assert.False(TestImages.Contains(stripped, "GPSLatitude"));
        Assert.Equal(TestImages.Webp(withMetadata: false), stripped);
        Assert.Equal((uint)(stripped.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(stripped.AsSpan(4)));
    }

    [Theory]
    [InlineData("image/jpeg")]
    [InlineData("image/png")]
    [InlineData("image/webp")]
    public void MalformedFiles_AreRejected(string mediaType)
    {
        var junk = mediaType switch
        {
            "image/jpeg" => new byte[] { 0xFF, 0xD8, 0xFF, 0xE1, 0xFF, 0xFF, 1, 2 }, // segment longer than file
            "image/png" => TestImages.Png()[..30],                                    // truncated
            _ => "RIFF\0\0\0\0WEBPEXIF\xFF\xFF\0\0"u8.ToArray(),
        };
        Assert.Throws<InvalidDataException>(() => ImageMetadata.Strip(junk, mediaType));
    }
}

/// <summary>Optional: set LUMA_REAL_PHOTOS to a folder of real JPEGs to check stripping on camera files.</summary>
public class RealPhotoMetadataTests
{
    [Fact]
    public void RealPhotos_LoseExif_KeepImageData()
    {
        var dir = Environment.GetEnvironmentVariable("LUMA_REAL_PHOTOS");
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
        foreach (var file in Directory.GetFiles(dir, "*.jpg"))
        {
            var original = File.ReadAllBytes(file);
            var stripped = ImageMetadata.Strip(original, "image/jpeg");
            Assert.True(TestImages.Contains(original, "Exif"), file);
            Assert.False(TestImages.Contains(stripped, "Exif"), file);
            Assert.True(stripped.Length < original.Length, file);
            Assert.Equal(original[^2..], stripped[^2..]); // still ends with EOI
            File.WriteAllBytes(Path.ChangeExtension(file, ".stripped.jpeg"), stripped);
        }
    }
}
