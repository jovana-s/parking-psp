using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Psp.Api.Infrastructure.Persistence;

namespace Psp.Api.Infrastructure.Security;

/// <summary>
/// Keys that protect the form on the payment page against requests from other sites. They are in the PSP database, so all
/// instances share them: a form shown by one instance can be sent to another. By default every instance would have its own.
/// </summary>
public static class FormProtectionKeys
{
    public static IServiceCollection AddSharedFormProtectionKeys(this IServiceCollection services)
    {
        services.AddDataProtection()
            .SetApplicationName("psp-api")
            .PersistKeysToDbContext<PspDbContext>();
        services.AddOptions<KeyManagementOptions>()
            .Configure<SecretProtector>((options, protector) => options.XmlEncryptor = new KeyEncryptor(protector));
        return services;
    }

    private const string Purpose = "data_protection_keys";

    /// <summary>Encrypts the keys with the master key, like the other secrets in the database.</summary>
    private sealed class KeyEncryptor(SecretProtector protector) : IXmlEncryptor
    {
        public EncryptedXmlInfo Encrypt(XElement plaintextElement) => new(
            new XElement("encryptedKey", protector.Protect(plaintextElement.ToString(SaveOptions.DisableFormatting), Purpose)),
            typeof(KeyDecryptor));
    }

    /// <summary>Created by the framework, which stores its name next to every key. Renaming it makes the stored keys unreadable.</summary>
    private sealed class KeyDecryptor(IServiceProvider services) : IXmlDecryptor
    {
        public XElement Decrypt(XElement encryptedElement) =>
            XElement.Parse(services.GetRequiredService<SecretProtector>().Unprotect(encryptedElement.Value, Purpose));
    }
}
