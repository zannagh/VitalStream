// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Crypto.Tests;

public sealed class WebhookSigningKeyTests
{
    private static readonly byte[] Secret = RandomNumberGenerator.GetBytes(32);

    [Fact]
    public void TheSigningKey_IsNeitherTheKeyWrapKeyNorTheVerifier()
    {
        var id = Guid.NewGuid();
        var kek = new byte[32];
        KekDerivation.FromCredential(Secret, id, kek, Vs1Suite.CredentialKeyLabel);

        var signing = WebhookSigningKey.Derive(Secret, id);

        Assert.NotEqual(kek, signing);
        Assert.NotEqual(CredentialWraps.ComputeVerifier(Secret, id), signing);
        Assert.NotEqual(WebhookSigningKey.Derive(Secret, Guid.NewGuid()), signing);
    }

    [Fact]
    public void AStoredKey_OpensOnlyUnderItsPepperAccountAndCredential()
    {
        using var pepper = NewPepper();
        using var other = NewPepper();
        var (user, id) = (Guid.NewGuid(), Guid.NewGuid());
        var key = WebhookSigningKey.Derive(Secret, id);
        var stored = WebhookSigningKey.Seal(pepper, user, id, key);

        Assert.Equal(key, WebhookSigningKey.Open(pepper, user, id, stored));
        Assert.ThrowsAny<CryptographicException>(() => WebhookSigningKey.Open(other, user, id, stored));
        Assert.ThrowsAny<CryptographicException>(() => WebhookSigningKey.Open(pepper, Guid.NewGuid(), id, stored));
        Assert.ThrowsAny<CryptographicException>(() => WebhookSigningKey.Open(pepper, user, Guid.NewGuid(), stored));
        Assert.ThrowsAny<CryptographicException>(() => WebhookSigningKey.Open(pepper, user, id, stored[..^1]));
    }

    [Fact]
    public void TheSignature_CoversIdTimestampAndBody()
    {
        var key = WebhookSigningKey.Derive(Secret, Guid.NewGuid());
        var signature = WebhookSigningKey.Sign(key, "a", "1", "{}"u8);

        Assert.Equal(HMACSHA256.HashData(key, "a.1.{}"u8), signature);
        Assert.NotEqual(signature, WebhookSigningKey.Sign(key, "b", "1", "{}"u8));
        Assert.NotEqual(signature, WebhookSigningKey.Sign(key, "a", "2", "{}"u8));
        Assert.NotEqual(signature, WebhookSigningKey.Sign(key, "a", "1", "[]"u8));
    }

    private static Pepper NewPepper() => Pepper.Create("synthetic");
}
