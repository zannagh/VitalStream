// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// Who a sealed read is for: the id that stands in the wraps' HPKE info (a credential id or a grant id), the account, the
/// key epoch of the wraps, and where they are kept. Cursors are bound to it.
/// </summary>
public sealed record SealedReader(Guid Id, Guid UserId, int KeyEpoch, SealedReaderKind Kind, Guid? GrantId = null)
{
    public static SealedReader Of(ApiCredential credential)
    {
        ArgumentNullException.ThrowIfNull(credential);
        return new SealedReader(credential.Id, credential.UserId, credential.KeyEpoch, SealedReaderKind.Credential);
    }

    public override string ToString() => nameof(SealedReader);
}
