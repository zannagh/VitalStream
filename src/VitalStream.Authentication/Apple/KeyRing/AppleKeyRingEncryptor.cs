// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;

namespace VitalStream.Authentication.Apple.KeyRing;

/// <summary>
/// Encrypts each key of the Apple key ring with AES-256-GCM under <see cref="AppleKeyRingKey"/> before it is written,
/// so the key files alone (a copied volume) do not open sealed sign-in state without the instance pepper.
/// </summary>
public sealed class AppleKeyRingEncryptor(AppleKeyRingKey key) : IXmlEncryptor
{
    public const string ElementName = "appleKeyRing";

    internal const int NonceSize = 12;

    internal const int TagSize = 16;

    internal static readonly byte[] Aad = Encoding.ASCII.GetBytes("VitalStream.Apple.KeyRing.v1");

    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        ArgumentNullException.ThrowIfNull(plaintextElement);
        var plaintext = Encoding.UTF8.GetBytes(plaintextElement.ToString(SaveOptions.DisableFormatting));
        var sealedBytes = new byte[NonceSize + TagSize + plaintext.Length];
        var nonce = sealedBytes.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using (var aes = new AesGcm(key.Value, TagSize))
        {
            aes.Encrypt(nonce, plaintext, sealedBytes.AsSpan(NonceSize + TagSize), sealedBytes.AsSpan(NonceSize, TagSize), Aad);
        }

        CryptographicOperations.ZeroMemory(plaintext);
        var element = new XElement(ElementName, new XAttribute("version", "1"), Convert.ToBase64String(sealedBytes));
        return new EncryptedXmlInfo(element, typeof(AppleKeyRingDecryptor));
    }
}
