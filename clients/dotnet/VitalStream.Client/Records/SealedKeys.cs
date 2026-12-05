// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Records;

/// <summary>The keys that come with sealed records: group keys locked to your public key, and data keys under them.</summary>
/// <param name="UserId">The account the records belong to.</param>
/// <param name="CredentialId">The API credential, webhook or management key the group keys are locked to.</param>
/// <param name="KeyEpoch">The account's key epoch.</param>
/// <param name="Groups">The group keys, sealed to your public key.</param>
/// <param name="DataKeys">The data keys, each sealed to its group's key.</param>
public sealed record SealedKeys(
    Guid UserId,
    Guid CredentialId,
    int KeyEpoch,
    IReadOnlyList<SealedGroupKey> Groups,
    IReadOnlyList<SealedRecordKey> DataKeys)
{
    /// <summary>Names the credential and counts the keys; leaves out the account.</summary>
    public override string ToString() =>
        $"SealedKeys(credential {CredentialId:N}, epoch {KeyEpoch}, {Groups?.Count ?? 0} group keys, {DataKeys?.Count ?? 0} data keys)";
}
