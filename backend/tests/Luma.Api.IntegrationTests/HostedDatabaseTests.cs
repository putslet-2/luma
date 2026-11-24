using System.Xml.Linq;
using Luma.Infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Luma.Api.IntegrationTests;

public class HostedDatabaseTests
{
    [Fact]
    public void NeonStyleUrl_BecomesAnNpgsqlConnectionString()
    {
        var cs = PostgresConnectionString.Normalize("postgresql://luma_owner:p%40ss@ep-cool-1.eu-central-1.aws.neon.tech/luma?sslmode=require&channel_binding=require");
        var b = new NpgsqlConnectionStringBuilder(cs);
        Assert.Equal("ep-cool-1.eu-central-1.aws.neon.tech", b.Host);
        Assert.Equal(5432, b.Port);
        Assert.Equal("luma", b.Database);
        Assert.Equal("luma_owner", b.Username);
        Assert.Equal("p@ss", b.Password);
        Assert.Equal(SslMode.Require, b.SslMode);
        Assert.Equal(ChannelBinding.Require, b.ChannelBinding);
    }

    [Fact]
    public void KeyValueConnectionStrings_AreUnchanged()
    {
        const string cs = "Host=localhost;Port=5432;Database=luma_dev;Username=luma";
        Assert.Equal(cs, PostgresConnectionString.Normalize(cs));
        Assert.Null(PostgresConnectionString.Normalize(null));
    }

    [Fact]
    public void MasterKey_EncryptsAndDecryptsTheKeyRing()
    {
        var master = DataProtectionMasterKey.From(new string('k', 48));
        var key = new XElement("key", new XAttribute("id", "1"), new XElement("secret", "very secret"));
        var encrypted = new MasterKeyXmlEncryptor(master).Encrypt(key);
        Assert.DoesNotContain("very secret", encrypted.EncryptedElement.ToString());

        var services = new ServiceCollection().AddSingleton(master).BuildServiceProvider();
        Assert.Equal(key.ToString(), new MasterKeyXmlDecryptor(services).Decrypt(encrypted.EncryptedElement).ToString());

        var other = new ServiceCollection().AddSingleton(DataProtectionMasterKey.From(new string('x', 48))).BuildServiceProvider();
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => new MasterKeyXmlDecryptor(other).Decrypt(encrypted.EncryptedElement));
    }

    [Fact]
    public void ShortMasterKeys_AreRejected() =>
        Assert.Throws<InvalidOperationException>(() => DataProtectionMasterKey.From("short"));
}
