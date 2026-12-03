// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>What opens the records of one answer or message, for the holder of the receiver's private key.</summary>
public sealed record SealedKeys(
    Guid UserId,
    Guid CredentialId,
    int KeyEpoch,
    IReadOnlyList<SealedGroupKey> Groups,
    IReadOnlyList<SealedRecordKey> DataKeys)
{
    public override string ToString() => nameof(SealedKeys);
}
