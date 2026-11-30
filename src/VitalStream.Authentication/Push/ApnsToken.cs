// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Push;

/// <summary>
/// The provider token APNs expects: an ES256 JWT with <c>kid</c> = key id, <c>iss</c> = team id and <c>iat</c>, signed
/// with the APNs key. Apple refuses tokens older than an hour and too frequent new ones, so one is reused for
/// <see cref="Lifetime"/>.
/// </summary>
public sealed class ApnsToken(IOptions<ApnsSecrets> secrets, TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(40);

    private readonly Lock gate = new();

    private string? current;

    private DateTimeOffset issuedAt = DateTimeOffset.MinValue;

    public string Get()
    {
        lock (gate)
        {
            var now = time.GetUtcNow();
            if (current is null || now - issuedAt >= Lifetime)
            {
                issuedAt = now;
                current = Sign(secrets.Value, now);
            }

            return current;
        }
    }

    private static string Sign(ApnsSecrets secrets, DateTimeOffset now)
    {
        var header = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string> { ["alg"] = "ES256", ["kid"] = secrets.KeyId! });
        var payload = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { ["iss"] = secrets.TeamId!, ["iat"] = now.ToUnixTimeSeconds() });
        var signingInput = Base64Url.EncodeToString(header) + "." + Base64Url.EncodeToString(payload);
        using var key = ECDsa.Create();
        key.ImportFromPem(secrets.PrivateKey);

        // .NET signs in the IEEE P1363 form (r || s), which is what JWS ES256 expects.
        var signature = key.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256);
        return signingInput + "." + Base64Url.EncodeToString(signature);
    }
}
