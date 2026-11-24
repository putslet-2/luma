using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Luma.Infrastructure.Data;

/// <summary>Connection strings as hosted Postgres providers (Neon, Render, Heroku-style) give them.</summary>
public static class PostgresConnectionString
{
    /// <summary>Turns a <c>postgres://user:pass@host:port/db?sslmode=require</c> URL into an Npgsql connection string.
    /// Anything else is returned unchanged.</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            !(value.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)))
            return value;

        var uri = new Uri(value);
        var userInfo = uri.UserInfo.Split(':', 2);
        var b = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : null,
        };
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            var v = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "";
            switch (kv[0].ToLowerInvariant())
            {
                case "sslmode": b.SslMode = Enum.Parse<SslMode>(v.Replace("-", ""), ignoreCase: true); break;
                case "channel_binding": b.ChannelBinding = Enum.Parse<ChannelBinding>(v, ignoreCase: true); break;
            }
        }
        return b.ConnectionString;
    }
}

/// <summary>Keeps the data-protection key ring in Postgres, for hosts without a permanent disk. The keys protect
/// health data at rest, so losing them would make that data unreadable. Each key is encrypted with
/// <see cref="MasterKeyXmlEncryptor"/> before it is stored, so a database copy alone can't decrypt anything.</summary>
public sealed class PostgresXmlRepository : IXmlRepository
{
    private readonly string connectionString;

    public PostgresXmlRepository(string connectionString)
    {
        this.connectionString = connectionString;
        using var conn = Open();
        using var cmd = new NpgsqlCommand(
            "CREATE TABLE IF NOT EXISTS data_protection_keys (friendly_name text PRIMARY KEY, xml text NOT NULL, created_at timestamptz NOT NULL DEFAULT now())", conn);
        cmd.ExecuteNonQuery();
    }

    private NpgsqlConnection Open()
    {
        var conn = new NpgsqlConnection(connectionString);
        conn.Open();
        return conn;
    }

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var conn = Open();
        using var cmd = new NpgsqlCommand("SELECT xml FROM data_protection_keys ORDER BY created_at", conn);
        using var reader = cmd.ExecuteReader();
        var list = new List<XElement>();
        while (reader.Read()) list.Add(XElement.Parse(reader.GetString(0)));
        return list;
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        using var conn = Open();
        using var cmd = new NpgsqlCommand("INSERT INTO data_protection_keys (friendly_name, xml) VALUES (@n, @x) ON CONFLICT (friendly_name) DO NOTHING", conn);
        cmd.Parameters.AddWithValue("n", friendlyName);
        cmd.Parameters.AddWithValue("x", element.ToString(SaveOptions.DisableFormatting));
        cmd.ExecuteNonQuery();
    }
}

/// <summary>The 32-byte master key (from configuration, never stored with the data) that encrypts the key ring.</summary>
public sealed record DataProtectionMasterKey(byte[] Key)
{
    /// <summary>Accepts base64 or any long random text (hashed to 32 bytes). Rejects short values.</summary>
    public static DataProtectionMasterKey From(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length < 32)
            throw new InvalidOperationException("DataProtection:MasterKey must be at least 32 characters of random text.");
        return new(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
    }
}

/// <summary>AES-GCM encryption of data-protection keys with <see cref="DataProtectionMasterKey"/>.</summary>
public sealed class MasterKeyXmlEncryptor(DataProtectionMasterKey master) : IXmlEncryptor
{
    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        var plain = System.Text.Encoding.UTF8.GetBytes(plaintextElement.ToString(SaveOptions.DisableFormatting));
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(master.Key, 16)) aes.Encrypt(nonce, plain, cipher, tag);
        var element = new XElement("masterKeyEncrypted",
            new XAttribute("nonce", Convert.ToBase64String(nonce)),
            new XAttribute("tag", Convert.ToBase64String(tag)),
            Convert.ToBase64String(cipher));
        return new EncryptedXmlInfo(element, typeof(MasterKeyXmlDecryptor));
    }
}

/// <summary>Reverses <see cref="MasterKeyXmlEncryptor"/>. Created by the data-protection system with the service provider.</summary>
public sealed class MasterKeyXmlDecryptor(IServiceProvider services) : IXmlDecryptor
{
    public XElement Decrypt(XElement encryptedElement)
    {
        var master = services.GetRequiredService<DataProtectionMasterKey>();
        var nonce = Convert.FromBase64String((string)encryptedElement.Attribute("nonce")!);
        var tag = Convert.FromBase64String((string)encryptedElement.Attribute("tag")!);
        var cipher = Convert.FromBase64String(encryptedElement.Value);
        var plain = new byte[cipher.Length];
        using (var aes = new AesGcm(master.Key, 16)) aes.Decrypt(nonce, cipher, tag, plain);
        return XElement.Parse(System.Text.Encoding.UTF8.GetString(plain));
    }
}
