using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Amazon.KeyManagementService;
using Amazon.KeyManagementService.Model;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;

namespace SubTrack.Api;

// The KMS key protects a fresh AES-256 data key for each ASP.NET key element.
// Only the encrypted data key, nonce, authentication tag and ciphertext are persisted.
internal sealed class KmsXmlEncryptor(KmsXmlCipher cipher) : IXmlEncryptor
{
    public EncryptedXmlInfo Encrypt(XElement plaintextElement) =>
        new(cipher.Encrypt(plaintextElement), typeof(KmsXmlDecryptor));
}

// Data Protection activates this type when it reads the persisted XML.
// Keep the public type name stable across application releases.
public sealed class KmsXmlDecryptor(IServiceProvider services) : IXmlDecryptor
{
    public XElement Decrypt(XElement encryptedElement) =>
        services.GetRequiredService<KmsXmlCipher>().Decrypt(encryptedElement);
}

internal sealed class KmsXmlCipher(IAmazonKeyManagementService kms, string keyArn)
{
    internal const string EnvelopeName = "kmsEnvelope";
    private static readonly byte[] AssociatedData =
        Encoding.UTF8.GetBytes("Subviora:AspNetCoreDataProtection:v1");

    private static Dictionary<string, string> EncryptionContext() => new()
    {
        ["Application"] = "Subviora",
        ["Purpose"] = "AspNetCoreDataProtection"
    };

    public XElement Encrypt(XElement element)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var response = kms.GenerateDataKeyAsync(new GenerateDataKeyRequest
        {
            KeyId = keyArn,
            KeySpec = DataKeySpec.AES_256,
            EncryptionContext = EncryptionContext()
        }, timeout.Token).GetAwaiter().GetResult();

        using var keyStream = response.Plaintext;
        using var encryptedKeyStream = response.CiphertextBlob;
        byte[] key = keyStream.ToArray();
        byte[] plaintext = [];
        try
        {
            plaintext = Encoding.UTF8.GetBytes(element.ToString(SaveOptions.DisableFormatting));
            byte[] nonce = RandomNumberGenerator.GetBytes(12);
            byte[] ciphertext = new byte[plaintext.Length];
            byte[] tag = new byte[16];

            using var aes = new AesGcm(key, tag.Length);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, AssociatedData);

            return new XElement(EnvelopeName,
                new XAttribute("version", "1"),
                new XElement("encryptedDataKey", Convert.ToBase64String(encryptedKeyStream.ToArray())),
                new XElement("nonce", Convert.ToBase64String(nonce)),
                new XElement("tag", Convert.ToBase64String(tag)),
                new XElement("ciphertext", Convert.ToBase64String(ciphertext)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
            ClearStream(keyStream);
        }
    }

    public XElement Decrypt(XElement envelope)
    {
        if (envelope.Name != EnvelopeName || (string?)envelope.Attribute("version") != "1")
            throw new CryptographicException("Unsupported Data Protection envelope.");

        byte[] encryptedKey = ReadField(envelope, "encryptedDataKey");
        byte[] nonce = ReadField(envelope, "nonce");
        byte[] tag = ReadField(envelope, "tag");
        byte[] ciphertext = ReadField(envelope, "ciphertext");
        if (encryptedKey.Length == 0 || nonce.Length != 12 || tag.Length != 16 || ciphertext.Length == 0)
            throw new CryptographicException("Invalid Data Protection envelope.");

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var encryptedKeyStream = new MemoryStream(encryptedKey, writable: false);
        var response = kms.DecryptAsync(new DecryptRequest
        {
            KeyId = keyArn,
            CiphertextBlob = encryptedKeyStream,
            EncryptionContext = EncryptionContext()
        }, timeout.Token).GetAwaiter().GetResult();

        using var keyStream = response.Plaintext;
        byte[] key = keyStream.ToArray();
        byte[] plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key, tag.Length);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, AssociatedData);

            using var xml = new MemoryStream(plaintext, writable: false);
            using var reader = System.Xml.XmlReader.Create(xml, new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                XmlResolver = null
            });
            return XElement.Load(reader, LoadOptions.PreserveWhitespace);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
            ClearStream(keyStream);
        }
    }

    private static byte[] ReadField(XElement envelope, string name) =>
        Convert.FromBase64String(envelope.Element(name)?.Value
            ?? throw new CryptographicException("Missing Data Protection envelope field."));

    private static void ClearStream(MemoryStream stream)
    {
        if (stream.TryGetBuffer(out var buffer))
            CryptographicOperations.ZeroMemory(buffer.AsSpan());
    }
}
