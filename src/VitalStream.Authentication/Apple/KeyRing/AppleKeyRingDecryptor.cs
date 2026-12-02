// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;

namespace VitalStream.Authentication.Apple.KeyRing;

/// <summary>Opens what <see cref="AppleKeyRingEncryptor"/> wrote. A wrong key or a changed file throws, and the key is not used.</summary>
public sealed class AppleKeyRingDecryptor : IXmlDecryptor
{
    private readonly AppleKeyRingKey key;

    /// <summary>Initializes a new instance of the <see cref="AppleKeyRingDecryptor"/> class. Data protection creates it with its own services.</summary>
    public AppleKeyRingDecryptor(IServiceProvider services)
    {
        key = services.GetRequiredService<AppleKeyRingKey>();
    }

    public XElement Decrypt(XElement encryptedElement) => Open(key, encryptedElement);

    internal static XElement Open(AppleKeyRingKey key, XElement encryptedElement)
    {
        ArgumentNullException.ThrowIfNull(encryptedElement);
        if (encryptedElement.Name != AppleKeyRingEncryptor.ElementName || (string?)encryptedElement.Attribute("version") != "1")
        {
            throw new CryptographicException("Not an Apple key ring element.");
        }

        var sealedBytes = Convert.FromBase64String(encryptedElement.Value);
        var headerSize = AppleKeyRingEncryptor.NonceSize + AppleKeyRingEncryptor.TagSize;
        if (sealedBytes.Length <= headerSize)
        {
            throw new CryptographicException("The Apple key ring element is truncated.");
        }

        var plaintext = new byte[sealedBytes.Length - headerSize];
        try
        {
            using (var aes = new AesGcm(key.Value, AppleKeyRingEncryptor.TagSize))
            {
                aes.Decrypt(
                    sealedBytes.AsSpan(0, AppleKeyRingEncryptor.NonceSize),
                    sealedBytes.AsSpan(headerSize),
                    sealedBytes.AsSpan(AppleKeyRingEncryptor.NonceSize, AppleKeyRingEncryptor.TagSize),
                    plaintext,
                    AppleKeyRingEncryptor.Aad);
            }

            return XElement.Parse(Encoding.UTF8.GetString(plaintext));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}
