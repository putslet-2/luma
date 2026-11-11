using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Luma.Infrastructure.Photos;

public sealed class PhotoOptions
{
    /// <summary>Folder for encrypted photo files. Outside the web root; never served directly.</summary>
    public string Path { get; set; } = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".luma", "photos");
    public long MaximumBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>Photos not used in a confirmed meal are deleted after this many hours.</summary>
    public int RetentionHours { get; set; } = 24;
}

public interface IPhotoStore
{
    Task<string> SaveAsync(byte[] content, CancellationToken ct);
    Task<byte[]?> ReadAsync(string key, CancellationToken ct);
    Task DeleteAsync(string key, CancellationToken ct);
}

/// <summary>
/// Stores each photo as an encrypted file under a random name. The name carries no user information,
/// and the bytes on disk are unreadable without the application's Data Protection keys.
/// </summary>
public sealed class EncryptedFilePhotoStore(IDataProtectionProvider dataProtection, IOptions<PhotoOptions> options) : IPhotoStore
{
    private readonly IDataProtector protector = dataProtection.CreateProtector("Luma.MealPhotos.v1");

    public async Task<string> SaveAsync(byte[] content, CancellationToken ct)
    {
        Directory.CreateDirectory(options.Value.Path);
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        await File.WriteAllBytesAsync(PathFor(key), protector.Protect(content), ct);
        return key;
    }

    public async Task<byte[]?> ReadAsync(string key, CancellationToken ct)
    {
        var path = PathFor(key);
        return File.Exists(path) ? protector.Unprotect(await File.ReadAllBytesAsync(path, ct)) : null;
    }

    public Task DeleteAsync(string key, CancellationToken ct)
    {
        var path = PathFor(key);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    private string PathFor(string key)
    {
        if (key.Length != 32 || !key.All(Uri.IsHexDigit)) throw new ArgumentException("Invalid photo key.", nameof(key));
        return System.IO.Path.Combine(options.Value.Path, key + ".bin");
    }
}

public static class ImageSniffer
{
    /// <summary>Identifies JPEG, PNG and WebP by their magic bytes; the client's content type is not trusted.</summary>
    public static string? DetectMediaType(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return "image/png";
        if (b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b.Slice(8, 4).SequenceEqual("WEBP"u8)) return "image/webp";
        return null;
    }
}
