// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Apple;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Apple;

/// <summary>The client secret and the start-time checks of the secrets, with an ephemeral key. No database.</summary>
public sealed class AppleSecretsTests : IDisposable
{
    private readonly FakeApple apple = new();

    private readonly TestClock clock = new();

    [Fact]
    public void ClientSecret_IsAnEs256JwtForTheTokenEndpoint()
    {
        var secret = new AppleClientSecret(Options.Create(Secrets()), clock).Get();

        Assert.True(JsonWebToken.TryParse(secret, out var token));
        Assert.Equal("ES256", token.Algorithm);
        Assert.Equal(FakeApple.KeyId, token.KeyId);
        Assert.Equal(FakeApple.TeamId, JsonWebToken.String(token.Payload, "iss"));
        Assert.Equal(FakeApple.ServicesId, JsonWebToken.String(token.Payload, "sub"));
        Assert.Equal(AppleUrls.Issuer, JsonWebToken.String(token.Payload, "aud"));
        var lifetime = JsonWebToken.Time(token.Payload, "exp") - JsonWebToken.Time(token.Payload, "iat");
        Assert.Equal(AppleClientSecret.Lifetime, lifetime);

        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(apple.ClientPublicKey, out _);
        Assert.True(key.VerifyData(token.SigningInput, token.Signature, HashAlgorithmName.SHA256));
    }

    [Fact]
    public void ClientSecret_IsCachedAndRenewedBeforeItExpires()
    {
        var secrets = new AppleClientSecret(Options.Create(Secrets()), clock);
        var first = secrets.Get();

        clock.Advance(AppleClientSecret.Lifetime - AppleClientSecret.RenewBefore - TimeSpan.FromSeconds(1));
        Assert.Equal(first, secrets.Get());

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.NotEqual(first, secrets.Get());
    }

    [Fact]
    public void Validation_PassesWithWellFormedSecrets()
    {
        Assert.True(Validate(Secrets()).Succeeded);
    }

    [Fact]
    public void Validation_NamesBadSecretsWithoutTheirValues()
    {
        using var rsa = RSA.Create(2048);
        var secrets = Secrets();
        secrets.PrivateKey = rsa.ExportPkcs8PrivateKeyPem();
        secrets.KeyId = "short";
        secrets.TeamId = null;

        var result = Validate(secrets);

        Assert.True(result.Failed);
        Assert.Contains(AppleSecrets.PrivateKeyName, result.FailureMessage, StringComparison.Ordinal);
        Assert.Contains(AppleSecrets.KeyIdName, result.FailureMessage, StringComparison.Ordinal);
        Assert.Contains(AppleSecrets.TeamIdName, result.FailureMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("short", result.FailureMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE KEY", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Validation_IgnoresSecretsWhileDisabled()
    {
        var validation = new AppleSecretsValidation(Options.Create(new AppleOptions { Enabled = false }));

        Assert.True(validation.Validate(null, new AppleSecrets()).Succeeded);
    }

    public void Dispose() => apple.Dispose();

    private static ValidateOptionsResult Validate(AppleSecrets secrets) =>
        new AppleSecretsValidation(Options.Create(new AppleOptions { Enabled = true })).Validate(null, secrets);

    private AppleSecrets Secrets() => new()
    {
        PrivateKey = apple.ClientKeyPem,
        KeyId = FakeApple.KeyId,
        TeamId = FakeApple.TeamId,
        ServicesId = FakeApple.ServicesId,
    };
}
