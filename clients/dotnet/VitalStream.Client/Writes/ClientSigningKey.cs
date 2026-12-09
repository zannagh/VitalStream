// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Client.Crypto;

namespace VitalStream.Client.Writes;

/// <summary>
/// A write client's Ed25519 signing key, for an account whose keys are on the owner's phone (docs/phone-keys.md). Give
/// <see cref="PublicKey"/> as the signing key when you make the write client on the web; the phone shows its eight words
/// (<see cref="Words"/>) before the owner approves it, and then checks every write against it. Keep the seed
/// (<see cref="ExportSeed"/>) where only you can read it.
/// </summary>
public sealed class ClientSigningKey : IDisposable
{
    private readonly Key key;

    private ClientSigningKey(Key key)
    {
        this.key = key;
        PublicKeyBytes = key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
        PublicKey = Convert.ToBase64String(PublicKeyBytes);
    }

    /// <summary>Gets the public key in base64, as the web form takes it.</summary>
    public string PublicKey { get; }

    /// <summary>Gets the public key's eight words under the role <c>api-signer</c>; approve on the phone only when they are these.</summary>
    public IReadOnlyList<string> Words => ReceiverWords.Of("api-signer", PublicKeyBytes);

    internal byte[] PublicKeyBytes { get; }

    /// <summary>Makes a new signing key.</summary>
    public static ClientSigningKey Generate() =>
        new(Key.Create(SignatureAlgorithm.Ed25519, new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport }));

    /// <summary>Reads a seed in base64, as <see cref="ExportSeed"/> gave it.</summary>
    public static ClientSigningKey Parse(string seedBase64)
    {
        ArgumentNullException.ThrowIfNull(seedBase64);
        byte[] seed;
        try
        {
            seed = Convert.FromBase64String(seedBase64.Trim());
        }
        catch (FormatException)
        {
            throw new FormatException("Not a seed in base64.");
        }

        return seed.Length == 32 ? FromSeed(seed) : throw new FormatException("A seed has 32 bytes.");
    }

    /// <summary>The 32-byte seed in base64. Never send it anywhere.</summary>
    public string ExportSeed() => Convert.ToBase64String(key.Export(KeyBlobFormat.RawPrivateKey));

    public void Dispose() => key.Dispose();

    public override string ToString() => nameof(ClientSigningKey);

    internal static ClientSigningKey FromSeed(byte[] seed) =>
        new(Key.Import(SignatureAlgorithm.Ed25519, seed, KeyBlobFormat.RawPrivateKey, new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport }));

    internal byte[] Sign(byte[] message) => SignatureAlgorithm.Ed25519.Sign(key, message);
}
