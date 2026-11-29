// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Apple;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Apple;

/// <summary>Identity token checks, against a fake Apple with an ephemeral key. No database.</summary>
public sealed class AppleTokenValidatorTests : IDisposable
{
    private const string Subject = "000000.synthetic-subject.0001";

    private const string Nonce = "synthetic-nonce";

    private readonly FakeApple apple = new();

    private readonly TestClock clock = new();

    private readonly AppleTokenValidator validator;

    public AppleTokenValidatorTests()
    {
        validator = new AppleTokenValidator(new AppleKeySet(new FakeAppleClients(apple), clock), clock);
    }

    [Fact]
    public async Task ValidToken_GivesSubjectAndInformationalEmail()
    {
        var identity = await ValidateAsync(apple.IdToken(Subject, FakeApple.ServicesId, Nonce, clock.Now));

        Assert.NotNull(identity);
        Assert.Equal(Subject, identity.Subject);
        Assert.True(identity.IsPrivateEmail);
    }

    [Fact]
    public async Task WrongAudience_IsRefused()
    {
        Assert.Null(await ValidateAsync(apple.IdToken(Subject, FakeApple.BundleId, Nonce, clock.Now)));
        Assert.Null(await ValidateAsync(apple.IdToken(Subject, FakeApple.ServicesId, Nonce, clock.Now, c => c["aud"] = new[] { FakeApple.ServicesId, "other" })));
    }

    [Fact]
    public async Task WrongOrMissingNonce_IsRefused()
    {
        Assert.Null(await ValidateAsync(apple.IdToken(Subject, FakeApple.ServicesId, "another-nonce", clock.Now)));
        Assert.Null(await ValidateAsync(apple.IdToken(Subject, FakeApple.ServicesId, nonce: null, clock.Now)));
    }

    [Fact]
    public async Task ExpiredToken_IsRefused()
    {
        var token = apple.IdToken(Subject, FakeApple.ServicesId, Nonce, clock.Now);
        clock.Advance(TimeSpan.FromMinutes(10));

        Assert.Null(await ValidateAsync(token));
    }

    [Fact]
    public async Task TokenIssuedInTheFuture_IsRefused()
    {
        Assert.Null(await ValidateAsync(apple.IdToken(Subject, FakeApple.ServicesId, Nonce, clock.Now.AddMinutes(6))));
    }

    [Fact]
    public async Task WrongIssuer_IsRefused()
    {
        Assert.Null(await ValidateAsync(apple.IdToken(Subject, FakeApple.ServicesId, Nonce, clock.Now, c => c["iss"] = "https://appleid.apple.com.example")));
    }

    [Fact]
    public async Task UnknownKid_IsRefusedAndRefetchesAtMostEveryThirtySeconds()
    {
        var claims = Claims();
        Assert.NotNull(await ValidateAsync(apple.Sign(claims)));
        var fetches = apple.KeyFetches;

        // Within the interval of the last fetch, an unknown kid is refused without asking Apple again.
        Assert.Null(await ValidateAsync(apple.Sign(claims, kid: "unknown-kid", key: apple.StrangerKey)));
        Assert.Equal(fetches, apple.KeyFetches);

        clock.Advance(AppleKeySet.UnknownKidRefetch);
        Assert.Null(await ValidateAsync(apple.Sign(claims, kid: "unknown-kid", key: apple.StrangerKey)));
        Assert.Null(await ValidateAsync(apple.Sign(claims, kid: "another-unknown-kid", key: apple.StrangerKey)));
        Assert.Equal(fetches + 1, apple.KeyFetches);

        clock.Advance(AppleKeySet.UnknownKidRefetch);
        Assert.Null(await ValidateAsync(apple.Sign(claims, kid: "unknown-kid", key: apple.StrangerKey)));
        Assert.Equal(fetches + 2, apple.KeyFetches);
    }

    [Fact]
    public async Task KnownKidWithAnotherKeysSignature_IsRefused()
    {
        Assert.Null(await ValidateAsync(apple.Sign(Claims(), key: apple.StrangerKey)));
    }

    [Fact]
    public async Task AlgorithmOtherThanRs256_IsRefused()
    {
        var unsigned = FakeApple.Encode(new { alg = "none", kid = FakeApple.SigningKid }) + "." + FakeApple.Encode(Claims()) + ".";
        Assert.Null(await ValidateAsync(unsigned));
        Assert.Null(await ValidateAsync(apple.Sign(Claims(), alg: "RS512")));
    }

    [Fact]
    public async Task ChangedPayload_IsRefused()
    {
        var parts = apple.IdToken(Subject, FakeApple.ServicesId, Nonce, clock.Now).Split('.');
        var other = apple.IdToken("000000.someone-else.0002", FakeApple.ServicesId, Nonce, clock.Now).Split('.');

        Assert.Null(await ValidateAsync(parts[0] + "." + other[1] + "." + parts[2]));
    }

    [Fact]
    public async Task AppleUnreachable_RefusesUnknownKeysButKeepsKnownOnes()
    {
        Assert.NotNull(await ValidateAsync(apple.Sign(Claims())));
        apple.KeysUnavailable = true;
        clock.Advance(AppleKeySet.UnknownKidRefetch);

        Assert.Null(await ValidateAsync(apple.Sign(Claims(), kid: "unknown-kid", key: apple.StrangerKey)));
        Assert.NotNull(await ValidateAsync(apple.Sign(Claims())));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-token")]
    [InlineData("a.b.c")]
    public async Task Garbage_IsRefused(string token)
    {
        Assert.Null(await ValidateAsync(token));
    }

    public void Dispose() => apple.Dispose();

    private Dictionary<string, object> Claims() => new()
    {
        ["iss"] = AppleUrls.Issuer,
        ["aud"] = FakeApple.ServicesId,
        ["sub"] = Subject,
        ["iat"] = clock.Now.ToUnixTimeSeconds(),
        ["exp"] = clock.Now.AddMinutes(10).ToUnixTimeSeconds(),
        ["nonce"] = Nonce,
    };

    private Task<AppleIdentity?> ValidateAsync(string token) =>
        validator.ValidateIdentityAsync(token, FakeApple.ServicesId, Nonce, CancellationToken.None);
}
