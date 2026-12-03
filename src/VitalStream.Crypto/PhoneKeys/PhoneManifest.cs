// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>An account's key list, signed by an identity key that only a phone holds. Layout: docs/phone-keys.md.</summary>
public sealed record PhoneManifest(
    Guid UserId,
    long KeyEpoch,
    long Counter,
    long SignedAtMs,
    byte[] PreviousHash,
    KeyChange Change,
    byte[] IdentityPublicKey,
    byte[] PreviousIdentityPublicKey,
    byte[] PreviousIdentitySignature,
    Guid SigningPhoneId,
    IReadOnlyList<ManifestPhone> Phones,
    IReadOnlyList<ManifestGroupKey> Groups,
    IReadOnlyList<ManifestGrant> Grants)
{
    public const long Version = 2;

    public const string Authority = "phone";

    public const int MaxGrants = 256;

    /// <summary>Gets a value indicating whether the previous identity key has to sign too.</summary>
    public bool ChangesIdentity => Change is KeyChange.Handover or KeyChange.Rotation or KeyChange.RotationForCause;

    public override string ToString() => nameof(PhoneManifest);

    /// <exception cref="PhoneManifestException">A rule is broken.</exception>
    internal byte[] ToBody()
    {
        PhoneManifestRules.Validate(this);
        return new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.PhoneManifestLabel)
            .Add(Version)
            .Add(Authority)
            .Add(UserId)
            .Add(KeyEpoch)
            .Add(Counter)
            .Add(SignedAtMs)
            .Add(PreviousHash)
            .Add((long)Change)
            .Add(IdentityPublicKey)
            .Add(PreviousIdentityPublicKey)
            .Add(PreviousIdentitySignature)
            .Add(SigningPhoneId)
            .Add(EncodePhones())
            .Add(EncodeGroups())
            .Add(EncodeGrants())
            .ToArray();
    }

    /// <summary>What the previous identity key signs when the identity key changes.</summary>
    internal byte[] ToChangeMessage() =>
        new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(Vs1Suite.KeyChangeLabel)
            .Add(Version)
            .Add(UserId)
            .Add(PreviousIdentityPublicKey)
            .Add(IdentityPublicKey)
            .Add(KeyEpoch)
            .Add((long)Change)
            .Add(PreviousHash)
            .ToArray();

    private byte[] EncodePhones()
    {
        var writer = new CanonicalWriter();
        foreach (var phone in Phones)
        {
            writer.Add(phone.PhoneId).Add(phone.SealingPublicKey).Add(phone.UploadPublicKey);
        }

        return writer.ToArray();
    }

    private byte[] EncodeGroups()
    {
        var writer = new CanonicalWriter();
        foreach (var group in Groups)
        {
            writer.AddAscii(group.Group).Add(group.GroupEpoch).Add(group.PublicKey);
        }

        return writer.ToArray();
    }

    private byte[] EncodeGrants()
    {
        var writer = new CanonicalWriter();
        foreach (var grant in Grants)
        {
            writer.Add(grant.GrantId).Add(grant.Hash);
        }

        return writer.ToArray();
    }
}
