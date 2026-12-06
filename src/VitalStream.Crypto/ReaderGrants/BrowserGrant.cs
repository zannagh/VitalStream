// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Immutable;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.ReaderGrants;

/// <summary>
/// A browser reader grant (docs/web-reading.md): the account's identity key lets one browser key read the listed groups,
/// at the listed group epochs, from <see cref="IssuedAtMs"/> until <see cref="ExpiresAtMs"/>. The phone signs it for the
/// approval request <see cref="RequestId"/>; the manifest lists its id with the SHA-256 of the signed bytes.
/// </summary>
public sealed record BrowserGrant(
    Guid UserId,
    Guid GrantId,
    long KeyEpoch,
    ImmutableArray<byte> ReceiverPublicKey,
    IReadOnlyList<GrantGroup> Groups,
    Guid RequestId,
    long IssuedAtMs,
    long ExpiresAtMs)
{
    public const long Version = 2;

    public const string Kind = "browser";

    public const string Access = "read";

    /// <summary>The size of the receiver's X25519 public key.</summary>
    public const int ReceiverKeySize = 32;

    /// <summary>The largest key or group epoch: 2^53 - 1, which every language holds exactly as a number.</summary>
    public const long MaxEpoch = (1L << 53) - 1;

    /// <summary>The longest a grant may run: 90 days.</summary>
    public const long MaxLifetimeMs = 90L * 24 * 60 * 60 * 1000;

    /// <summary>How far ahead of a verifier's clock a grant may be signed: one day, as for manifests.</summary>
    public const long MaxAheadMs = 24L * 60 * 60 * 1000;

    public override string ToString() => nameof(BrowserGrant);

    /// <exception cref="BrowserGrantException">A field rule is broken.</exception>
    internal byte[] ToBody()
    {
        BrowserGrantRules.Validate(this);
        var groups = new CanonicalWriter();
        foreach (var group in Groups)
        {
            groups.AddAscii(group.Group).Add(group.GroupEpoch);
        }

        return new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.GrantLabel)
            .Add(Version)
            .Add(UserId)
            .Add(GrantId)
            .Add(Kind)
            .Add(Access)
            .Add(KeyEpoch)
            .Add(ReceiverPublicKey.AsSpan())
            .Add(groups.ToArray())
            .Add(RequestId)
            .Add(IssuedAtMs)
            .Add(ExpiresAtMs)
            .ToArray();
    }
}
