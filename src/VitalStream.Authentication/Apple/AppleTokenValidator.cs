// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Verifies JWTs Apple signed: identity tokens and server-to-server notifications. Every check fails closed and
/// none says why, so a caller cannot probe them one by one.
/// <list type="bullet">
/// <item>alg is RS256 (never <c>none</c>, never chosen by the token beyond that), kid names a key in Apple's JWKS.</item>
/// <item>The RS256 signature verifies with that key.</item>
/// <item>iss is exactly <see cref="AppleUrls.Issuer"/>; aud is exactly the expected client id (a string, or an array
/// holding only it).</item>
/// <item>Identity tokens: exp is in the future, iat is not more than <see cref="ClockSkew"/> ahead, the nonce equals the
/// expected one (compared in constant time) and sub is present and at most 255 characters.</item>
/// </list>
/// </summary>
public sealed class AppleTokenValidator(AppleKeySet keySet, TimeProvider time)
{
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    /// <summary>The identity in an identity token for <paramref name="audience"/> and <paramref name="nonce"/>, or null.</summary>
    public async Task<AppleIdentity?> ValidateIdentityAsync(string? idToken, string audience, string nonce, CancellationToken cancellationToken)
    {
        var payload = await VerifyAsync(idToken, [audience], cancellationToken);
        if (payload is not { } claims)
        {
            return null;
        }

        var now = time.GetUtcNow();
        var expires = JsonWebToken.Time(claims, "exp");
        var issued = JsonWebToken.Time(claims, "iat");
        var subject = JsonWebToken.String(claims, "sub");
        var presentedNonce = JsonWebToken.String(claims, "nonce");
        if (expires is null || now >= expires || issued is null || issued > now + ClockSkew ||
            string.IsNullOrEmpty(subject) || subject.Length > 255 || presentedNonce is null ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(presentedNonce), Encoding.UTF8.GetBytes(nonce)))
        {
            return null;
        }

        var email = JsonWebToken.String(claims, "email");
        return new AppleIdentity(subject, email is { Length: <= 320 } ? email : null, JsonWebToken.Flag(claims, "is_private_email"));
    }

    /// <summary>
    /// The claims of a server-to-server notification for one of <paramref name="audiences"/>, or null. These have no
    /// exp or nonce; iat must not be ahead of this host's clock by more than <see cref="ClockSkew"/>.
    /// </summary>
    public async Task<JsonElement?> ValidateNotificationAsync(string? payloadToken, IReadOnlyCollection<string> audiences, CancellationToken cancellationToken)
    {
        var payload = await VerifyAsync(payloadToken, audiences, cancellationToken);
        var issued = payload is { } claims ? JsonWebToken.Time(claims, "iat") : null;
        return issued is null || issued > time.GetUtcNow() + ClockSkew ? null : payload;
    }

    private static bool HasAudience(JsonElement claims, IReadOnlyCollection<string> audiences)
    {
        if (!claims.TryGetProperty("aud", out var aud))
        {
            return false;
        }

        if (aud.ValueKind == JsonValueKind.String)
        {
            return audiences.Contains(aud.GetString()!, StringComparer.Ordinal);
        }

        return aud.ValueKind == JsonValueKind.Array && aud.GetArrayLength() == 1 &&
               aud[0].ValueKind == JsonValueKind.String && audiences.Contains(aud[0].GetString()!, StringComparer.Ordinal);
    }

    private async Task<JsonElement?> VerifyAsync(string? text, IReadOnlyCollection<string> audiences, CancellationToken cancellationToken)
    {
        if (!JsonWebToken.TryParse(text, out var token) || token.Algorithm != "RS256" || token.KeyId is not { Length: > 0 and <= 128 } kid)
        {
            return null;
        }

        var key = await keySet.FindAsync(kid, cancellationToken);
        if (key is null)
        {
            return null;
        }

        using var rsa = RSA.Create(key.Value);
        if (!rsa.VerifyData(token.SigningInput, token.Signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
        {
            return null;
        }

        var claims = token.Payload;
        return JsonWebToken.String(claims, "iss") == AppleUrls.Issuer && HasAudience(claims, audiences) ? claims : null;
    }
}
