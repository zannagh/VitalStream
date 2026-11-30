// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VitalStream.Authentication.Apple;

namespace VitalStream.Web.Tests.Apple;

/// <summary>
/// Apple as the tests see it: an ephemeral RSA signing key published as a JWKS, a token endpoint that redeems codes
/// the test registered, and a maker of signed tokens. Nothing here is a real key or a real user.
/// </summary>
internal sealed class FakeApple : IDisposable
{
    public const string ServicesId = "test.vitalstream.web";

    public const string BundleId = "test.vitalstream.app";

    public const string KeyId = "TESTKEY001";

    public const string TeamId = "TESTTEAM01";

    public const string SigningKid = "fake-apple-kid-1";

    private readonly ConcurrentDictionary<string, string> codes = new(StringComparer.Ordinal);

    public FakeApple()
    {
        using var clientKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ClientKeyPem = clientKey.ExportPkcs8PrivateKeyPem();
        ClientPublicKey = clientKey.ExportSubjectPublicKeyInfo();
    }

    /// <summary>Gets Apple's token signing key (ephemeral).</summary>
    public RSA SigningKey { get; } = RSA.Create(2048);

    /// <summary>Gets a key that is not in the JWKS.</summary>
    public RSA StrangerKey { get; } = RSA.Create(2048);

    /// <summary>Gets the PEM of an ephemeral P-256 key standing in for the Sign in with Apple key.</summary>
    public string ClientKeyPem { get; }

    public byte[] ClientPublicKey { get; }

    public int KeyFetches { get; set; }

    public bool KeysUnavailable { get; set; }

    /// <summary>Gets the forms posted to the token endpoint.</summary>
    public ConcurrentQueue<Dictionary<string, string>> TokenRequests { get; } = new();

    /// <summary>Gets the forms posted to the revoke endpoint.</summary>
    public ConcurrentQueue<Dictionary<string, string>> RevokeRequests { get; } = new();

    /// <summary>Gets or sets a value indicating whether the revoke endpoint fails.</summary>
    public bool RevokeFails { get; set; }

    /// <summary>Gets or sets what runs while the revoke endpoint answers (a test looking at the server meanwhile).</summary>
    public Func<Task>? OnRevoke { get; set; }

    /// <summary>The refresh token the token endpoint hands out with <paramref name="code"/>.</summary>
    public static string RefreshTokenFor(string code) => "synthetic-refresh-" + code;

    public static string Encode(object value) => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(value));

    /// <summary>The settings that enable Sign in with Apple against this fake, with the key ring in <paramref name="keyRing"/>.</summary>
    public (string Key, string Value)[] Settings(string keyRing) =>
    [
        ("VitalStream:Apple:Enabled", "true"),
        ("VitalStream:Apple:AppBundleId", BundleId),
        ("VitalStream:Apple:KeyRingDirectory", keyRing),
        (AppleSecrets.PrivateKeyName, ClientKeyPem),
        (AppleSecrets.KeyIdName, KeyId),
        (AppleSecrets.TeamIdName, TeamId),
        (AppleSecrets.ServicesIdName, ServicesId),
    ];

    /// <summary>A new code the token endpoint will answer (once) with <paramref name="idToken"/>.</summary>
    public string IssueCode(string idToken)
    {
        var code = "c" + Guid.NewGuid().ToString("N");
        codes[code] = idToken;
        return code;
    }

    public string? Redeem(string code) => codes.TryRemove(code, out var token) ? token : null;

    public HttpMessageHandler Handler() => new FakeAppleHandler(this);

    /// <summary>The JWKS document.</summary>
    public byte[] Jwks()
    {
        var parameters = SigningKey.ExportParameters(includePrivateParameters: false);
        var jwk = new Dictionary<string, string>
        {
            ["kty"] = "RSA",
            ["kid"] = SigningKid,
            ["use"] = "sig",
            ["alg"] = "RS256",
            ["n"] = Base64Url.EncodeToString(parameters.Modulus),
            ["e"] = Base64Url.EncodeToString(parameters.Exponent),
        };
        return JsonSerializer.SerializeToUtf8Bytes(new { keys = new[] { jwk } });
    }

    /// <summary>An identity token; <paramref name="change"/> edits the claims before signing.</summary>
    public string IdToken(string subject, string audience, string? nonce, DateTimeOffset now, Action<Dictionary<string, object>>? change = null)
    {
        var claims = new Dictionary<string, object>
        {
            ["iss"] = AppleUrls.Issuer,
            ["aud"] = audience,
            ["sub"] = subject,
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.AddMinutes(10).ToUnixTimeSeconds(),
            ["email"] = "relay-" + subject[..6] + "@privaterelay.example",
            ["is_private_email"] = "true",
        };
        if (nonce is not null)
        {
            claims["nonce"] = nonce;
        }

        change?.Invoke(claims);
        return Sign(claims);
    }

    public string Sign(object claims, string alg = "RS256", string kid = SigningKid, RSA? key = null)
    {
        var input = Encode(new { alg, kid }) + "." + Encode(claims);
        var signature = (key ?? SigningKey).SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return input + "." + Base64Url.EncodeToString(signature);
    }

    public void Dispose()
    {
        SigningKey.Dispose();
        StrangerKey.Dispose();
    }
}
