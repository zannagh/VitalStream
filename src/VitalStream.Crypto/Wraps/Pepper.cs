// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// The instance pepper: 256 bits kept outside Postgres and its backups, used as the HKDF salt of every passphrase KEK.
/// A stolen database without the pepper gives no way to test passphrases offline. The id is stored with each wrap
/// and bound into its AAD, so a new pepper can replace the old one wrap by wrap at the next unlock. The bytes live in
/// libsodium memory (locked, zeroed on dispose) and are copied out only into a caller's stack buffer while in use.
/// </summary>
public sealed class Pepper : IDisposable
{
    public const int Size = 32;

    private readonly Key key;

    private Pepper(string id, Key key)
    {
        Id = id;
        this.key = key;
    }

    /// <summary>Gets the pepper id, printable ASCII. Not secret.</summary>
    public string Id { get; }

    /// <summary>Copies the pepper; the caller zeroes its own copy.</summary>
    public static Pepper FromBytes(string id, ReadOnlySpan<byte> value)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        if (id.Any(c => c < '!' || c > '~'))
        {
            throw new ArgumentException("A pepper id must be printable ASCII without spaces.", nameof(id));
        }

        if (value.Length != Size)
        {
            throw new ArgumentException("A pepper must be 32 bytes.", nameof(value));
        }

        var exportable = new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport };
        return new Pepper(id, Key.Import(MacAlgorithm.HmacSha256, value, KeyBlobFormat.RawSymmetricKey, in exportable));
    }

    /// <summary>Creates a new random pepper, for instance setup or rotation.</summary>
    public static Pepper Create(string id)
    {
        Span<byte> value = stackalloc byte[Size];
        RandomNumberGenerator.Fill(value);
        try
        {
            return FromBytes(id, value);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(value);
        }
    }

    /// <summary>Copies the pepper out once, to write it to the instance's secret store.</summary>
    public byte[] Export()
    {
        var value = new byte[Size];
        CopyTo(value);
        return value;
    }

    public void Dispose() => key.Dispose();

    public override string ToString() => nameof(Pepper);

    /// <summary>Copies the bytes into <paramref name="destination"/> (32 bytes); the caller zeroes it after use.</summary>
    /// <exception cref="ObjectDisposedException">The pepper was disposed.</exception>
    internal void CopyTo(Span<byte> destination)
    {
        if (!key.TryExport(KeyBlobFormat.RawSymmetricKey, destination, out var written) || written != Size)
        {
            throw new CryptographicException("The pepper could not be read.");
        }
    }
}
