// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Browsing;

/// <summary>
/// How much one read of a whole range may load, decrypt and take. Reaching <see cref="MaxRows"/>,
/// <see cref="MaxTotalCiphertextBytes"/> or <see cref="ReadTime"/> ends the read with what it has, and says so; the
/// other two limits fail it.
/// </summary>
public sealed record SampleRangeLimits
{
    public int MaxRows { get; init; } = 100_000;

    /// <summary>The ciphertext one read may open; it may load one chunk beyond that before it notices.</summary>
    public long MaxTotalCiphertextBytes { get; init; } = 32 * 1024 * 1024;

    public int ChunkRows { get; init; } = 500;

    /// <summary>After this long no further chunk is opened.</summary>
    public TimeSpan ReadTime { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>The most one read may take in all, a stuck query included.</summary>
    public TimeSpan Deadline { get; init; } = TimeSpan.FromSeconds(15);

    public TimeSpan StatementTimeout { get; init; } = TimeSpan.FromSeconds(5);
}
