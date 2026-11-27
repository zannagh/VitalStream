// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.DataKeys;

/// <summary>What a sealed data key is bound to: opening it under any other user, group or epoch fails.</summary>
/// <param name="UserId">Owner of the data key.</param>
/// <param name="Group">Type group whose key the data key is sealed to.</param>
/// <param name="GroupEpoch">Epoch of that group key.</param>
public sealed record DataKeyContext(Guid UserId, string Group, long GroupEpoch)
{
    /// <summary>Encodes the HPKE <c>info</c>: <c>canon("VS1", "dek", user_id, group, group_epoch)</c>.</summary>
    public byte[] ToHpkeInfo() => new CanonicalWriter()
        .Add(Vs1Suite.Name)
        .Add(Vs1Suite.DataKeyLabel)
        .Add(UserId)
        .AddAscii(Group)
        .Add(GroupEpoch)
        .ToArray();

    /// <summary>Prints no user id or group, so the context can never leak into logs.</summary>
    public override string ToString() => nameof(DataKeyContext);
}
