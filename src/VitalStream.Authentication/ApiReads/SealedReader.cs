// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// Who a sealed read is for: the id that stands in the wraps' HPKE info (a credential id or a grant id), the account, the
/// key epoch of the wraps, and where they are kept. Cursors are bound to it.
/// </summary>
public sealed record SealedReader
{
    private SealedReader(Guid id, Guid userId, int keyEpoch, SealedReaderKind kind, Guid? grantId)
    {
        (Id, UserId, KeyEpoch, Kind, GrantId) = (id, userId, keyEpoch, kind, grantId);
    }

    public Guid Id { get; }

    public Guid UserId { get; }

    public int KeyEpoch { get; }

    public SealedReaderKind Kind { get; }

    /// <summary>Gets the checked grant whose wraps a <see cref="SealedReaderKind.CredentialGrant"/> reader is served.</summary>
    public Guid? GrantId { get; }

    public static SealedReader Of(ApiCredential credential)
    {
        ArgumentNullException.ThrowIfNull(credential);
        return Credential(credential.Id, credential.UserId, credential.KeyEpoch);
    }

    /// <summary>A credential with no grant in force: it is served no wraps.</summary>
    public static SealedReader Credential(Guid credentialId, Guid userId, int keyEpoch) =>
        new(credentialId, userId, keyEpoch, SealedReaderKind.Credential, null);

    /// <summary>A browser reader grant's wraps; the grant id stands in their HPKE info.</summary>
    public static SealedReader BrowserGrant(Guid grantId, Guid userId, int keyEpoch) =>
        new(grantId, userId, keyEpoch, SealedReaderKind.BrowserGrant, null);

    public override string ToString() => nameof(SealedReader);

    /// <summary>
    /// The reader of a credential grant in force. Only <c>CredentialGrantAccess</c> calls this, after checking the grant:
    /// the reader is the one way to its wraps.
    /// </summary>
    internal static SealedReader CheckedCredentialGrant(Guid credentialId, Guid userId, int keyEpoch, Guid grantId) =>
        new(credentialId, userId, keyEpoch, SealedReaderKind.CredentialGrant, grantId);
}
