// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Immutable;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.ReaderGrants;

/// <summary>
/// The fields every grant kind shares (docs/web-reading.md, docs/phone-keys.md). Field 10, <see cref="SubjectId"/>, is the
/// approval request a browser grant answers, or the API credential a credential grant re-approves.
/// </summary>
internal sealed record GrantFields(
    string Kind,
    Guid UserId,
    Guid GrantId,
    long KeyEpoch,
    ImmutableArray<byte> ReceiverPublicKey,
    IReadOnlyList<GrantGroup> Groups,
    Guid SubjectId,
    long IssuedAtMs,
    long ExpiresAtMs,
    string Access = BrowserGrant.Access)
{
    public override string ToString() => nameof(GrantFields);

    /// <exception cref="BrowserGrantException">A field rule is broken.</exception>
    public byte[] ToBody()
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
            .Add(BrowserGrant.Version)
            .Add(UserId)
            .Add(GrantId)
            .Add(Kind)
            .Add(Access)
            .Add(KeyEpoch)
            .Add(ReceiverPublicKey.AsSpan())
            .Add(groups.ToArray())
            .Add(SubjectId)
            .Add(IssuedAtMs)
            .Add(ExpiresAtMs)
            .ToArray();
    }
}
