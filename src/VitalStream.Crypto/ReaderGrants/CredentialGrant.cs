// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Immutable;

namespace VitalStream.Crypto.ReaderGrants;

/// <summary>
/// A credential grant (docs/phone-keys.md, "API keys and webhooks"): after the move to phone keys, the account's identity
/// key lets the API reader or webhook key <see cref="CredentialId"/>, whose receiver key is <see cref="ReceiverPublicKey"/>,
/// read the listed groups at the listed epochs until <see cref="ExpiresAtMs"/>. The layout of a browser grant, with kind
/// <c>"credential"</c> and the credential's id in field 10; it may run as long as a credential does.
/// </summary>
public sealed record CredentialGrant(
    Guid UserId,
    Guid GrantId,
    long KeyEpoch,
    ImmutableArray<byte> ReceiverPublicKey,
    IReadOnlyList<GrantGroup> Groups,
    Guid CredentialId,
    long IssuedAtMs,
    long ExpiresAtMs)
{
    public const string Kind = "credential";

    /// <summary>The longest a credential grant may run: 366 days, a credential's longest life and a day.</summary>
    public const long MaxLifetimeMs = 366L * 24 * 60 * 60 * 1000;

    public override string ToString() => nameof(CredentialGrant);

    /// <exception cref="BrowserGrantException">A field rule is broken.</exception>
    internal byte[] ToBody() => Fields().ToBody();

    internal GrantFields Fields() =>
        new(Kind, UserId, GrantId, KeyEpoch, ReceiverPublicKey, Groups, CredentialId, IssuedAtMs, ExpiresAtMs);

    internal static CredentialGrant From(GrantFields fields) => new(
        fields.UserId, fields.GrantId, fields.KeyEpoch, fields.ReceiverPublicKey, fields.Groups, fields.SubjectId,
        fields.IssuedAtMs, fields.ExpiresAtMs);
}
