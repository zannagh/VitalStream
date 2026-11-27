// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// Argon2id parameters of a passphrase wrap, stored in <c>key_wraps.kdf</c> and bound into the wrap's AAD. New wraps
/// use <see cref="Default"/>. Unwrapping accepts anything from <see cref="Floor"/> to <see cref="Ceiling"/>: the floor
/// stops a database writer from downgrading a wrap, the ceiling stops one from making an unlock allocate unbounded
/// memory or time. A wrap that opens with parameters below the default reports <see cref="NeedsRewrap"/>, so raising
/// the default upgrades wraps at the next unlock instead of locking anyone out.
/// </summary>
/// <param name="MemoryKib">Memory in KiB (1024 bytes).</param>
/// <param name="Iterations">Number of passes.</param>
/// <param name="Parallelism">Lanes; libsodium supports exactly one.</param>
public sealed record KdfParameters(long MemoryKib, long Iterations, int Parallelism)
{
    /// <summary>Algorithm name as stored and as bound into the AAD.</summary>
    public const string Argon2id = "argon2id";

    /// <summary>KDF name of the recovery and credential wraps, which derive their KEK from a random secret.</summary>
    public const string HkdfSha256 = "hkdf-sha256";

    /// <summary>Gets the parameters of every new passphrase wrap: 128 MiB, 3 passes, 1 lane.</summary>
    public static KdfParameters Default { get; } = new(128 * 1024, 3, 1);

    /// <summary>Gets the smallest parameters an unwrap accepts: 64 MiB, 3 passes, 1 lane.</summary>
    public static KdfParameters Floor { get; } = new(64 * 1024, 3, 1);

    /// <summary>
    /// Gets the largest parameters an unwrap accepts: 256 MiB, 6 passes, 1 lane. Room for one step up from the
    /// default, while two concurrent unlocks still fit a 1 GiB server.
    /// </summary>
    public static KdfParameters Ceiling { get; } = new(256 * 1024, 6, 1);

    /// <summary>Gets <c>canon("hkdf-sha256")</c>, the KDF field of recovery and credential wraps.</summary>
    internal static byte[] HkdfField { get; } = new CanonicalWriter().Add(HkdfSha256).ToArray();

    /// <summary>Refuses parameters below the floor or above the ceiling, before any work is done.</summary>
    /// <exception cref="CryptographicException">The parameters are outside the allowed range.</exception>
    public void EnsureAllowed()
    {
        if (MemoryKib < Floor.MemoryKib || MemoryKib > Ceiling.MemoryKib
            || Iterations < Floor.Iterations || Iterations > Ceiling.Iterations
            || Parallelism != 1)
        {
            throw new CryptographicException("The wrap's KDF parameters are outside the allowed range.");
        }
    }

    /// <summary>
    /// Gets a value indicating whether a wrap with these parameters asks for less work than <see cref="Default"/>. After
    /// it opened, the caller wraps the root key again with <see cref="RootKeyWraps.WrapWithPassphrase(Keys.RootKey, WrapHeader, string, Pepper)"/>
    /// and replaces the row (as it does when the wrap's pepper id is not the current pepper's).
    /// </summary>
    public bool NeedsRewrap => MemoryKib < Default.MemoryKib || Iterations < Default.Iterations;

    /// <summary>Encodes the KDF field of a passphrase wrap's AAD: <c>canon("argon2id", memory_kib, iterations, parallelism)</c>.</summary>
    internal byte[] ToField() => new CanonicalWriter()
        .Add(Argon2id)
        .Add(MemoryKib)
        .Add(Iterations)
        .Add((long)Parallelism)
        .ToArray();
}
