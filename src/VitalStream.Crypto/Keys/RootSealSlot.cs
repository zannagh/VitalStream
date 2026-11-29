// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.Keys;

/// <summary>
/// Where a private key sealed under the root key belongs: the user's identity key (<c>users.wrapped_identity_key</c>)
/// one group key (<c>group_keys.wrapped_private_key</c>) or an API credential's access key
/// (<c>api_credentials.sealed_access_key</c>). AAD = <c>canon("VS1", "rk-seal", user_id, key_epoch, target,
/// group_epoch)</c> with target <c>identity</c>, the group name or <c>credential:&lt;id as 32 hex digits&gt;</c>, and
/// group epoch 0 for the identity key and access keys. Group names hold no colon, so the targets cannot collide.
/// </summary>
public sealed record RootSealSlot
{
    /// <summary>Target name of the identity key; never a group name.</summary>
    public const string IdentityTarget = "identity";

    /// <summary>Target prefix of a credential's access key.</summary>
    public const string CredentialTargetPrefix = "credential:";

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

    /// <summary>Gets the algorithm of the private key the slot holds; null for an access key, which is plain key bytes.</summary>
    internal Algorithm? Algorithm => Target == IdentityTarget ? SignatureAlgorithm.Ed25519
        : IsCredential ? null
        : KeyAgreementAlgorithm.X25519;

    internal bool IsCredential => Target.StartsWith(CredentialTargetPrefix, StringComparison.Ordinal);

    public static RootSealSlot Identity(Guid userId, long keyEpoch) => new(userId, keyEpoch, IdentityTarget, 0);

    public static RootSealSlot Group(Guid userId, long keyEpoch, string group, long groupEpoch)
    {
        if (group is null || !Vs1TypeGroups.Groups.Contains(group))
        {
            throw new ArgumentException("Unknown group.", nameof(group));
        }

        return new RootSealSlot(userId, keyEpoch, group, groupEpoch);
    }

    /// <summary>The slot of an API credential's access key, sealed under the root key of <paramref name="keyEpoch"/>.</summary>
    public static RootSealSlot Credential(Guid userId, long keyEpoch, Guid credentialId) =>
        new(userId, keyEpoch, CredentialTargetPrefix + credentialId.ToString("N"), 0);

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
