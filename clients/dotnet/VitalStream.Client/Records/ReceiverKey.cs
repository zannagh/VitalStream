// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Client.Crypto;

namespace VitalStream.Client.Records;

/// <summary>
/// Your X25519 key pair: the private key opens records, the public key is what you paste into VitalStream.
/// <see cref="ToString"/> shows only the public key.
/// </summary>
public sealed class ReceiverKey
{
    private readonly byte[] privateKey;

    private ReceiverKey(byte[] privateKey)
    {
        using var key = Hpke.ImportPrivate(privateKey);
        this.privateKey = privateKey;
        PublicKey = Convert.ToBase64String(key.PublicKey.Export(KeyBlobFormat.RawPublicKey));
    }

    /// <summary>Gets the public key in base64, as VitalStream asks for it.</summary>
    public string PublicKey { get; }

    /// <summary>
    /// Gets the public key's eight words. After the account's keys move to the owner's phone, the phone shows the words of the
    /// key it is asked to approve; approve only when they are these.
    /// </summary>
    public IReadOnlyList<string> Words => ReceiverWords.Of(Convert.FromBase64String(PublicKey));

    internal byte[] PrivateKeyBytes => privateKey;

    /// <summary>Makes a new key pair. Save <see cref="ExportPrivateKey"/> where only you can read it.</summary>
    public static ReceiverKey Generate()
    {
        using var key = Key.Create(KeyAgreementAlgorithm.X25519, Hpke.Exportable());
        return new ReceiverKey(key.Export(KeyBlobFormat.RawPrivateKey));
    }

    /// <summary>Reads a private key in base64, as the key files of the examples hold it.</summary>
    public static ReceiverKey Parse(string privateKeyBase64)
    {
        ArgumentNullException.ThrowIfNull(privateKeyBase64);
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(privateKeyBase64.Trim());
        }
        catch (FormatException)
        {
            throw new FormatException("Not a private key in base64.");
        }

        return bytes.Length == 32 ? new ReceiverKey(bytes) : throw new FormatException("A private key has 32 bytes.");
    }

    /// <summary>The private key in base64. Never send it anywhere.</summary>
    public string ExportPrivateKey() => Convert.ToBase64String(privateKey);

    /// <inheritdoc/>
    public override string ToString() => $"ReceiverKey(public {PublicKey})";
}
