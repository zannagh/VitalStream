// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// One API credential moved into a new key epoch: the fields that change on its row (its integrity tag is over the row
/// as it was, <see cref="OldRowMac"/>, so the save can tell the row was not changed since) and its group wraps under
/// the new epoch. Holds no secret and no key.
/// </summary>
public sealed record CarriedCredential(Guid Id, byte[] OldRowMac, int KeyEpoch, byte[] SealedAccessKey, byte[] RowMac, IReadOnlyList<KeyWrap> Wraps)
{
    /// <summary>New rows for one save attempt, so a retried attempt never sees entities a failed one was tracking.</summary>
    public IEnumerable<KeyWrap> WrapRows() => Wraps.Select(w => new KeyWrap
    {
        Id = w.Id, UserId = w.UserId, Kind = w.Kind, Group = w.Group, GroupEpoch = w.GroupEpoch, CredentialId = w.CredentialId,
        KeyEpoch = w.KeyEpoch, Kdf = w.Kdf, Nonce = w.Nonce, Ciphertext = w.Ciphertext,
    });

    public override string ToString() => nameof(CarriedCredential);
}
