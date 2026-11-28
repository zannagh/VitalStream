// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.Tests;

public sealed class ManifestTests : IDisposable
{
    private static readonly Guid UserId = Guid.Parse("00000000-0000-4000-8000-000000000001");

    private readonly Key identity = SigningKeys.Create();

    private readonly Key queueSigning = SigningKeys.Create();

    private readonly Key groupKey = GroupKeys.Create();

    public void Dispose()
    {
        identity.Dispose();
        queueSigning.Dispose();
        groupKey.Dispose();
    }

    [Fact]
    public void FullRotation_IsFollowedByAPinnedPhone_AndAResetIsNot()
    {
        var first = ManifestSigner.Sign(Manifest(identity, 1, 1), identity);
        var pin = ManifestVerifier.VerifyFirstUse(first, UserId, Fingerprint(SigningKeys.IdentityRole, identity), Fingerprint(SigningKeys.QueueSigningRole, queueSigning), DateTimeOffset.UtcNow).Pin;
        using var rotatedKey = SigningKeys.Create();
        var rotated = ManifestSigner.Sign(Rotation(identity, rotatedKey, forCause: false), rotatedKey);
        var forCause = ManifestSigner.Sign(Rotation(identity, rotatedKey, forCause: true), rotatedKey);
        using var resetKey = SigningKeys.Create();
        var reset = ManifestSigner.Sign(Manifest(resetKey, 2, 2), resetKey);

        var check = ManifestVerifier.Verify(rotated, pin, DateTimeOffset.UtcNow);

        Assert.Equal(ManifestOutcome.IdentityRotated, check.Outcome);
        Assert.Equal(SigningKeys.PublicKeyBytes(rotatedKey), check.Pin.IdentityPublicKey);
        Assert.Equal(ManifestOutcome.NeedsConfirmation, ManifestVerifier.Verify(forCause, pin, DateTimeOffset.UtcNow).Outcome);
        Assert.Throws<CryptographicException>(() => ManifestVerifier.Verify(reset, pin, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Sign_RefusesAnInvalidCrossSignature()
    {
        using var rotatedKey = SigningKeys.Create();
        var flagChanged = Rotation(identity, rotatedKey, forCause: false) with
        {
            PreviousIdentitySignature = ManifestSigner.CrossSign(identity, UserId, SigningKeys.PublicKeyBytes(rotatedKey), 2, forCause: true),
        };

        Assert.Throws<CryptographicException>(() => ManifestSigner.Sign(flagChanged, rotatedKey));
    }

    [Fact]
    public void NextCounter_FollowsTheClock_AndAlwaysIncreases()
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(1_767_225_600_123);

        Assert.Equal(1_767_225_600_123, ManifestSigner.NextCounter(5, now));
        Assert.Equal(1_767_225_600_124, ManifestSigner.NextCounter(1_767_225_600_123, now));
        Assert.Throws<OverflowException>(() => ManifestSigner.NextCounter(long.MaxValue, now));
    }

    [Fact]
    public void GeneratedKeys_PassThePublicKeyRules()
    {
        for (var i = 0; i < 32; i++)
        {
            using var ed = SigningKeys.Create();
            using var x = GroupKeys.Create();
            Assert.True(PublicKeyRules.IsAcceptableEd25519(SigningKeys.PublicKeyBytes(ed)));
            Assert.True(PublicKeyRules.IsAcceptableX25519(GroupKeys.PublicKeyBytes(x)));
        }
    }

    [Fact]
    public void Sign_RefusesAKeyThatIsNotTheManifestsIdentityKey_AndInvalidManifests()
    {
        using var other = SigningKeys.Create();

        Assert.Throws<ArgumentException>(() => ManifestSigner.Sign(Manifest(identity, 1, 1), other));
        Assert.Throws<CryptographicException>(() => ManifestSigner.Sign(Manifest(identity, 1, 0), identity));
        Assert.Throws<CryptographicException>(() => ManifestSigner.Sign(Manifest(identity, 1, 1) with { PreviousIdentityPublicKey = SigningKeys.PublicKeyBytes(other) }, identity));
    }

    [Fact]
    public void Fingerprints_DependOnTheRole()
    {
        var publicKey = SigningKeys.PublicKeyBytes(identity);

        Assert.NotEqual(SigningKeys.Fingerprint(SigningKeys.IdentityRole, publicKey), SigningKeys.Fingerprint(SigningKeys.QueueSigningRole, publicKey));
        Assert.Throws<ArgumentException>(() => SigningKeys.Fingerprint("other", publicKey));
    }

    [Fact]
    public void QueueSigningKey_RoundTripsThroughItsSeed()
    {
        var seed = SigningKeys.ExportSeed(queueSigning);
        using var loaded = SigningKeys.FromSeed(seed);

        Assert.Equal(SigningKeys.PublicKeyBytes(queueSigning), SigningKeys.PublicKeyBytes(loaded));
        Assert.Throws<ArgumentException>(() => SigningKeys.FromSeed(seed[..31]));
        Assert.Throws<ArgumentException>(() => SigningKeys.ExportSeed(groupKey));
    }

    [Fact]
    public void ManifestTypes_PrintNoKeys()
    {
        var manifest = Manifest(identity, 1, 1);
        var pin = new ManifestPin(UserId, [1], 1, 1, [2]);
        object[] values = [manifest, manifest.Groups[0], pin, new ManifestCheck(manifest, pin, ManifestOutcome.Accepted)];

        foreach (var value in values)
        {
            Assert.Equal(value.GetType().Name, value.ToString());
        }
    }

    private KeyManifest Rotation(Key oldKey, Key newKey, bool forCause) => Manifest(newKey, 2, 2) with
    {
        PreviousIdentityPublicKey = SigningKeys.PublicKeyBytes(oldKey),
        PreviousIdentitySignature = ManifestSigner.CrossSign(oldKey, UserId, SigningKeys.PublicKeyBytes(newKey), 2, forCause),
        ForCause = forCause,
    };

    private static byte[] Fingerprint(string role, Key key) => SigningKeys.Fingerprint(role, SigningKeys.PublicKeyBytes(key));

    private KeyManifest Manifest(Key identityKey, long keyEpoch, long counter) => new(
        UserId,
        keyEpoch,
        counter,
        SigningKeys.PublicKeyBytes(identityKey),
        SigningKeys.PublicKeyBytes(queueSigning),
        [new ManifestGroupKey("vitals", 1, GroupKeys.PublicKeyBytes(groupKey))]);
}
