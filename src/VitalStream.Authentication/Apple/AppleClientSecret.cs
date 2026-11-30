// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// The client secret for Apple's token endpoint: an ES256 JWT signed with the Sign in with Apple key, with
/// <c>iss</c> = team id, <c>sub</c> = Services ID, <c>aud</c> = <see cref="AppleUrls.Issuer"/>. Apple allows up to six
/// months; this one lives <see cref="Lifetime"/> and is reused until <see cref="RenewBefore"/> is left, so a leaked
/// secret is soon worthless and the key signs a few times an hour at most.
/// </summary>
public sealed class AppleClientSecret(IOptions<AppleSecrets> secrets, TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    public static readonly TimeSpan RenewBefore = TimeSpan.FromMinutes(5);

    private readonly Lock gate = new();

    private string? current;

    private DateTimeOffset expiresAt = DateTimeOffset.MinValue;

    public string Get()
    {
        lock (gate)
        {
            var now = time.GetUtcNow();
            if (current is null || now >= expiresAt - RenewBefore)
            {
                // Signed first: a key that fails to sign must not leave the old secret in place with a new lifetime.
                var expires = now + Lifetime;
                current = Sign(secrets.Value, now, expires);
                expiresAt = expires;
            }

            return current;
        }
    }

    private static string Sign(AppleSecrets secrets, DateTimeOffset now, DateTimeOffset expires)
    {
        var header = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string> { ["alg"] = "ES256", ["kid"] = secrets.KeyId! });
        var payload = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["iss"] = secrets.TeamId!,
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = expires.ToUnixTimeSeconds(),
            ["aud"] = AppleUrls.Issuer,
            ["sub"] = secrets.ServicesId!,
        });
        var signingInput = Base64Url.EncodeToString(header) + "." + Base64Url.EncodeToString(payload);
        using var key = ECDsa.Create();
        key.ImportFromPem(secrets.PrivateKey);

        // .NET signs in the IEEE P1363 form (r || s), which is what JWS ES256 expects.
        var signature = key.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256);
        return signingInput + "." + Base64Url.EncodeToString(signature);
    }
}
