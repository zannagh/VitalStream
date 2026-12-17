// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.Keys;

/// <summary>
/// Where a private key sealed under the root key belongs: the user's identity key (formerly <c>users.wrapped_identity_key</c>) or
/// one group key (<c>group_keys.wrapped_private_key</c>). AAD = <c>canon("VS1", "rk-seal", user_id, key_epoch, target,
/// group_epoch)</c> with target <c>identity</c> or the group name, and group epoch 0 for the identity key.
/// </summary>
public sealed record RootSealSlot
{
    /// <summary>Target name of the identity key; never a group name.</summary>
    public const string IdentityTarget = "identity";

    private RootSealSlot(Guid userId, long keyEpoch, string target, long groupEpoch)
    {
        UserId = userId;
        KeyEpoch = keyEpoch;
        Target = target;
        GroupEpoch = groupEpoch;
    }

    public Guid UserId { get; }

    public long KeyEpoch { get; }

    public string Target { get; }

    public long GroupEpoch { get; }

    /// <summary>Gets the algorithm of the private key the slot holds.</summary>
    internal Algorithm Algorithm => Target == IdentityTarget ? SignatureAlgorithm.Ed25519 : KeyAgreementAlgorithm.X25519;

    public static RootSealSlot Identity(Guid userId, long keyEpoch) => new(userId, keyEpoch, IdentityTarget, 0);

    public static RootSealSlot Group(Guid userId, long keyEpoch, string group, long groupEpoch)
    {
        if (group is null || !Vs1TypeGroups.Groups.Contains(group))
        {
            throw new ArgumentException("Unknown group.", nameof(group));
        }

        return new RootSealSlot(userId, keyEpoch, group, groupEpoch);
    }

    public override string ToString() => nameof(RootSealSlot);

    internal byte[] ToAad() => new CanonicalWriter()
        .Add(Vs1Suite.Name)
        .Add(Vs1Suite.RootSealLabel)
        .Add(UserId)
        .Add(KeyEpoch)
        .AddAscii(Target)
        .Add(GroupEpoch)
        .ToArray();
}
