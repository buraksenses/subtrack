using System.Security.Cryptography;
using System.Xml.Linq;
using Amazon.KeyManagementService;
using Amazon.KeyManagementService.Model;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using SubTrack.Api;
using Xunit;

namespace SubTrack.Api.Tests;

public sealed class KmsXmlCipherTests
{
    private const string KeyArn = "arn:aws:kms:eu-central-1:123456789012:key/test";
    private static readonly byte[] WrappedKey = [1, 2, 3, 4];

    private static KmsXmlCipher CreateCipher()
    {
        // This fake represents KMS only. The actual AES-GCM implementation is exercised.
        byte[] key = RandomNumberGenerator.GetBytes(32);
        var kms = new Mock<IAmazonKeyManagementService>(MockBehavior.Strict);
        kms.Setup(x => x.GenerateDataKeyAsync(It.IsAny<GenerateDataKeyRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((GenerateDataKeyRequest request, CancellationToken _) =>
            {
                Assert.Equal(KeyArn, request.KeyId);
                Assert.Equal(DataKeySpec.AES_256, request.KeySpec);
                AssertContext(request.EncryptionContext);
                return new GenerateDataKeyResponse
                {
                    Plaintext = new MemoryStream(key.ToArray()),
                    CiphertextBlob = new MemoryStream(WrappedKey.ToArray())
                };
            });
        kms.Setup(x => x.DecryptAsync(It.IsAny<DecryptRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DecryptRequest request, CancellationToken _) =>
            {
                Assert.Equal(KeyArn, request.KeyId);
                AssertContext(request.EncryptionContext);
                Assert.Equal(WrappedKey, request.CiphertextBlob.ToArray());
                return new DecryptResponse { Plaintext = new MemoryStream(key.ToArray()) };
            });
        return new KmsXmlCipher(kms.Object, KeyArn);
    }

    private static void AssertContext(Dictionary<string, string> context)
    {
        Assert.Equal("Subviora", context["Application"]);
        Assert.Equal("AspNetCoreDataProtection", context["Purpose"]);
    }

    [Fact]
    public void EncryptedXmlRoundTripsThroughDecryptor()
    {
        var cipher = CreateCipher();
        var plaintext = new XElement("masterKey", "test-only-secret");
        var encrypted = cipher.Encrypt(plaintext);
        Assert.DoesNotContain("test-only-secret", encrypted.ToString());
        Assert.NotNull(encrypted.Element("encryptedDataKey"));

        using var services = new ServiceCollection().AddSingleton(cipher).BuildServiceProvider();
        var decryptor = new KmsXmlDecryptor(services);
        Assert.True(XNode.DeepEquals(plaintext, decryptor.Decrypt(encrypted)));
    }

    [Theory]
    [InlineData("ciphertext")]
    [InlineData("tag")]
    [InlineData("nonce")]
    public void TamperedEnvelopeIsRejected(string field)
    {
        var cipher = CreateCipher();
        var encrypted = cipher.Encrypt(new XElement("masterKey", "test-only-secret"));
        var element = encrypted.Element(field)!;
        byte[] bytes = Convert.FromBase64String(element.Value);
        bytes[0] ^= 1;
        element.Value = Convert.ToBase64String(bytes);
        Assert.ThrowsAny<CryptographicException>(() => cipher.Decrypt(encrypted));
    }

    [Fact]
    public void UnknownEnvelopeVersionIsRejected()
    {
        var cipher = CreateCipher();
        var encrypted = cipher.Encrypt(new XElement("masterKey", "test-only-secret"));
        encrypted.SetAttributeValue("version", "2");
        Assert.Throws<CryptographicException>(() => cipher.Decrypt(encrypted));
    }
}
