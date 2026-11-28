// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Sync;

namespace VitalStream.Crypto.Tests;

public sealed class SyncFreshnessTests
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    [Fact]
    public void Statement_VerifiesOnlyForItsUserManifestTimeAndKey()
    {
        using var qsk = SigningKeys.Create();
        using var other = SigningKeys.Create();
        var publicKey = SigningKeys.PublicKeyBytes(qsk);
        var user = Guid.NewGuid();
        var manifest = RandomNumberGenerator.GetBytes(200);
        var now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
        var issuedAt = now.ToUnixTimeMilliseconds();

        var signature = SyncFreshness.Sign(qsk, user, manifest, issuedAt);

        Assert.True(SyncFreshness.Verify(publicKey, user, manifest, issuedAt, signature, now, MaxAge));
        Assert.False(SyncFreshness.Verify(SigningKeys.PublicKeyBytes(other), user, manifest, issuedAt, signature, now, MaxAge));
        Assert.False(SyncFreshness.Verify(publicKey, Guid.NewGuid(), manifest, issuedAt, signature, now, MaxAge));
        Assert.False(SyncFreshness.Verify(publicKey, user, [.. manifest, 0], issuedAt, signature, now, MaxAge));
        Assert.False(SyncFreshness.Verify(publicKey, user, manifest, issuedAt + 1, signature, now, MaxAge));
        Assert.False(SyncFreshness.Verify(publicKey, user, manifest, issuedAt, signature, now + MaxAge + TimeSpan.FromMilliseconds(1), MaxAge));
        Assert.False(SyncFreshness.Verify(publicKey, user, manifest, issuedAt, signature, now - MaxAge - TimeSpan.FromMilliseconds(1), MaxAge));
    }
}
