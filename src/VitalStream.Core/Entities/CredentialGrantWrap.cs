// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// One group key the phone sealed to a re-approved credential's receiver key (HPKE <c>receiver-wrap</c>, the credential's id,
/// the grant's key epoch). Apart from <see cref="KeyWrap"/>: its group epoch is the phone's, which <c>group_keys</c> does not
/// hold. It goes with its grant.
/// </summary>
public sealed class CredentialGrantWrap
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public Guid GrantId { get; set; }

    public TypeGroup Group { get; set; }

    public long GroupEpoch { get; set; }

    public required byte[] Enc { get; set; }

    public required byte[] Ciphertext { get; set; }
}
