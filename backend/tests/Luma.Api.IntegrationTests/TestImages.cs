using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Luma.Api.IntegrationTests;

/// <summary>Builds small, structurally valid images, optionally carrying fake GPS metadata.</summary>
public static class TestImages
{
    public const string FakeGps = "GPSLatitude=48.8566;GPSLongitude=2.3522";

    public static byte[] Png(bool withMetadata = true)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, 1);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), 1);
        ihdr[8] = 8; ihdr[9] = 2; // 8-bit RGB
        Chunk(ms, "IHDR", ihdr);
        if (withMetadata)
        {
            Chunk(ms, "tEXt", Encoding.ASCII.GetBytes("Comment\0" + FakeGps));
            Chunk(ms, "eXIf", Encoding.ASCII.GetBytes("MM\0*" + FakeGps));
        }

        using (var raw = new MemoryStream())
        {
            using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true)) z.Write([0, 255, 128, 0]); // filter + 1 RGB pixel
            Chunk(ms, "IDAT", raw.ToArray());
        }

        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    public static byte[] Jpeg(bool withMetadata = true)
    {
        using var ms = new MemoryStream();
        ms.Write([0xFF, 0xD8]);
        Segment(ms, 0xE0, Encoding.ASCII.GetBytes("JFIF\0\x01\x01\0\0\x01\0\x01\0\0"));
        if (withMetadata)
        {
            Segment(ms, 0xE1, Encoding.ASCII.GetBytes("Exif\0\0MM\0*" + FakeGps));
            Segment(ms, 0xED, Encoding.ASCII.GetBytes("Photoshop 3.0\0" + FakeGps));
            Segment(ms, 0xFE, Encoding.ASCII.GetBytes("comment " + FakeGps));
        }

        Segment(ms, 0xE2, Encoding.ASCII.GetBytes("ICC_PROFILE\0colour"));
        Segment(ms, 0xDB, new byte[65]); // quantisation table
        ms.Write([0xFF, 0xDA, 0x00, 0x08, 1, 1, 0, 0, 0x3F, 0]); // start of scan
        ms.Write("PIXELDATA"u8);
        ms.Write([0xFF, 0xD9]);
        return ms.ToArray();
    }

    public static byte[] Webp(bool withMetadata = true)
    {
        using var body = new MemoryStream();
        body.Write("WEBP"u8);
        var vp8x = new byte[10];
        vp8x[0] = (byte)(withMetadata ? 0x08 | 0x04 : 0);
        RiffChunk(body, "VP8X", vp8x);
        RiffChunk(body, "VP8L", [0x2F, 0, 0, 0, 0]);
        if (withMetadata)
        {
            RiffChunk(body, "EXIF", Encoding.ASCII.GetBytes("MM\0*" + FakeGps));
            RiffChunk(body, "XMP ", Encoding.ASCII.GetBytes("<x:xmpmeta>" + FakeGps + "</x:xmpmeta>"));
        }

        var b = body.ToArray();
        var riff = new byte[8 + b.Length];
        "RIFF"u8.CopyTo(riff);
        BinaryPrimitives.WriteUInt32LittleEndian(riff.AsSpan(4), (uint)b.Length);
        b.CopyTo(riff, 8);
        return riff;
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
        s.Write(len);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(len, Crc32([.. typeBytes, .. data]));
        s.Write(len);
    }

    private static void Segment(Stream s, byte marker, byte[] data)
    {
        s.Write([0xFF, marker, (byte)((data.Length + 2) >> 8), (byte)((data.Length + 2) & 0xFF)]);
        s.Write(data);
    }

    private static void RiffChunk(Stream s, string fourCc, byte[] data)
    {
        s.Write(Encoding.ASCII.GetBytes(fourCc));
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)data.Length);
        s.Write(size);
        s.Write(data);
        if (data.Length % 2 == 1) s.WriteByte(0);
    }

    public static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }

        return ~crc;
    }

    public static bool Contains(byte[] haystack, string text) => haystack.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;
}
