// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Apple's token signing keys (JWKS), fetched from <see cref="AppleUrls.Keys"/> and cached. A token with a key id not in
/// the cache triggers one refetch, at most every <see cref="UnknownKidRefetch"/>, so made-up key ids cannot make this
/// host hammer Apple; the cache is also refreshed after <see cref="MaxAge"/>. Only RSA signing keys of at least 2048
/// bits for RS256 are kept. If a fetch fails the old keys stay.
/// </summary>
public sealed class AppleKeySet(IHttpClientFactory clients, TimeProvider time)
{
    public static readonly TimeSpan UnknownKidRefetch = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    private readonly SemaphoreSlim gate = new(1, 1);

    private Dictionary<string, RSAParameters> keys = new(StringComparer.Ordinal);

    private DateTimeOffset fetchedAt = DateTimeOffset.MinValue;

    private DateTimeOffset attemptedAt = DateTimeOffset.MinValue;

    /// <summary>The public key with id <paramref name="kid"/>, or null if Apple does not list one.</summary>
    public async Task<RSAParameters?> FindAsync(string kid, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (now - fetchedAt < MaxAge && keys.TryGetValue(kid, out var cached))
        {
            return cached;
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            now = time.GetUtcNow();
            var wanted = !keys.ContainsKey(kid) || now - fetchedAt >= MaxAge;
            if (wanted && now - attemptedAt >= UnknownKidRefetch)
            {
                attemptedAt = now;
                await RefreshAsync(now, cancellationToken);
            }

            return keys.TryGetValue(kid, out var found) ? found : null;
        }
        finally
        {
            gate.Release();
        }
    }

    private static Dictionary<string, RSAParameters> Parse(JsonElement root)
    {
        var parsed = new Dictionary<string, RSAParameters>(StringComparer.Ordinal);
        if (!root.TryGetProperty("keys", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return parsed;
        }

        foreach (var jwk in list.EnumerateArray().Take(32))
        {
            var kid = JsonWebToken.String(jwk, "kid");
            var usable = JsonWebToken.String(jwk, "kty") == "RSA" && JsonWebToken.String(jwk, "use") is null or "sig" &&
                         JsonWebToken.String(jwk, "alg") is null or "RS256";
            if (kid is null || !usable || !TryRsa(jwk, out var parameters))
            {
                continue;
            }

            parsed[kid] = parameters;
        }

        return parsed;
    }

    private static bool TryRsa(JsonElement jwk, out RSAParameters parameters)
    {
        parameters = default;
        try
        {
            var modulus = Base64Url.DecodeFromChars(JsonWebToken.String(jwk, "n") ?? string.Empty);
            var exponent = Base64Url.DecodeFromChars(JsonWebToken.String(jwk, "e") ?? string.Empty);
            var bits = modulus.Length * 8;
            if (bits < 2048 || bits > 8192 || exponent.Length is 0 or > 8)
            {
                return false;
            }

            parameters = new RSAParameters { Modulus = modulus, Exponent = exponent };
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    // A failure keeps the keys there were; the next attempt waits for the refetch interval either way.
    private async Task RefreshAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            using var client = clients.CreateClient(AppleUrls.HttpClientName);
            using var response = await client.GetAsync(AppleUrls.Keys, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return;
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
            var parsed = Parse(document.RootElement);
            if (parsed.Count > 0)
            {
                keys = parsed;
                fetchedAt = now;
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException)
        {
            // Unreachable or malformed: keep the cache.
        }
    }
}
