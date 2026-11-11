using System.Buffers.Binary;
using System.Text;

namespace Luma.Infrastructure.Photos;

/// <summary>
/// Removes hidden metadata from photos before they are stored or sent to the AI: EXIF (GPS location, device,
/// date/time, serial numbers), XMP, IPTC and comments. Pixel data and colour information (JFIF, ICC profile,
/// Adobe colour transform) are kept, so the image looks the same. Works on the container structure only — no
/// decoding or re-encoding. Throws <see cref="InvalidDataException"/> for malformed files.
/// </summary>
public static class ImageMetadata
{
    public static byte[] Strip(byte[] image, string mediaType) => mediaType switch
    {
        "image/jpeg" => StripJpeg(image),
        "image/png" => StripPng(image),
        "image/webp" => StripWebp(image),
        _ => throw new InvalidDataException($"Unsupported image type {mediaType}."),
    };

    // JPEG: SOI, then segments (FF xx + 2-byte big-endian length) until SOS, then entropy-coded data to EOI.
    private static byte[] StripJpeg(byte[] b)
    {
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) throw new InvalidDataException("Not a JPEG.");
        using var output = new MemoryStream(b.Length);
        output.Write(b, 0, 2);
        var i = 2;
        while (i < b.Length)
        {
            if (b[i] != 0xFF) throw new InvalidDataException("Malformed JPEG segment.");
            var marker = b[i + 1];
            if (marker == 0xFF) { i++; continue; } // fill byte
            if (marker == 0xDA) // start of scan: copy the rest unchanged
            {
                output.Write(b, i, b.Length - i);
                return output.ToArray();
            }

            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7)) { output.Write(b, i, 2); i += 2; continue; } // no length
            if (i + 4 > b.Length) throw new InvalidDataException("Truncated JPEG.");
            var length = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(i + 2));
            if (length < 2 || i + 2 + length > b.Length) throw new InvalidDataException("Bad JPEG segment length.");

            // Keep APP0 (JFIF), APP2 (ICC colour profile), APP14 (Adobe colour transform) and all non-APP segments.
            // Drop APP1 (EXIF/XMP), APP3–APP13 (incl. APP13 Photoshop/IPTC), APP15 and COM (comments).
            var drop = marker is 0xE1 or (>= 0xE3 and <= 0xED) or 0xEF or 0xFE;
            if (!drop) output.Write(b, i, 2 + length);
            i += 2 + length;
        }

        throw new InvalidDataException("JPEG has no image data.");
    }

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly HashSet<string> PngMetadataChunks = ["eXIf", "tEXt", "zTXt", "iTXt", "tIME"];

    // PNG: signature, then chunks (4-byte length, 4-byte type, data, 4-byte CRC).
    private static byte[] StripPng(byte[] b)
    {
        if (b.Length < 8 || !b.AsSpan(0, 8).SequenceEqual(PngSignature)) throw new InvalidDataException("Not a PNG.");
        using var output = new MemoryStream(b.Length);
        output.Write(PngSignature);
        var i = 8;
        while (i + 12 <= b.Length)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(i));
            if (length > int.MaxValue || i + 12 + (long)length > b.Length) throw new InvalidDataException("Bad PNG chunk length.");
            var type = Encoding.ASCII.GetString(b, i + 4, 4);
            var total = 12 + (int)length;
            if (!PngMetadataChunks.Contains(type)) output.Write(b, i, total);
            i += total;
            if (type == "IEND") return output.ToArray();
        }

        throw new InvalidDataException("PNG has no IEND chunk.");
    }

    // WebP: "RIFF" size "WEBP", then chunks (FourCC, 4-byte little-endian size, data padded to even length).
    private static byte[] StripWebp(byte[] b)
    {
        if (b.Length < 12 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WEBP")
            throw new InvalidDataException("Not a WebP.");
        using var body = new MemoryStream(b.Length);
        body.Write("WEBP"u8);
        var i = 12;
        var vp8xOffset = -1;
        while (i + 8 <= b.Length)
        {
            var fourCc = Encoding.ASCII.GetString(b, i, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i + 4));
            var padded = (long)size + (size & 1);
            if (i + 8 + padded > b.Length) throw new InvalidDataException("Bad WebP chunk size.");
            if (fourCc is not ("EXIF" or "XMP "))
            {
                if (fourCc == "VP8X") vp8xOffset = (int)body.Position;
                body.Write(b, i, 8 + (int)padded);
            }

            i += 8 + (int)padded;
        }

        var result = body.ToArray();
        if (vp8xOffset >= 0 && vp8xOffset + 8 < result.Length)
        {
            result[vp8xOffset + 8] &= unchecked((byte)~(0x08 | 0x04)); // clear "has EXIF" and "has XMP" flags
        }

        var riff = new byte[8 + result.Length];
        "RIFF"u8.CopyTo(riff);
        BinaryPrimitives.WriteUInt32LittleEndian(riff.AsSpan(4), (uint)result.Length);
        result.CopyTo(riff, 8);
        return riff;
    }
}
