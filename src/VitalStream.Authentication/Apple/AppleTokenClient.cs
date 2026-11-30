// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Calls Apple's token endpoints. <see cref="ExchangeAsync"/> trades an authorization code (single use, valid for five
/// minutes on Apple's side) for the identity token and the refresh token; the access token in the response is not
/// kept. <see cref="RevokeAsync"/> revokes a refresh token, which ends the user's grant to the app at Apple. Anything
/// but a success yields null or false, also when the client secret cannot be signed (a removed or broken key).
/// </summary>
public sealed class AppleTokenClient(IHttpClientFactory clients, AppleClientSecret clientSecret, IOptions<AppleSecrets> secrets)
{
    /// <summary>Codes are short; anything longer than this is not one.</summary>
    public const int MaxCodeLength = 512;

    /// <summary>Refresh tokens are short too; a longer one is not kept.</summary>
    public const int MaxRefreshTokenLength = 1024;

    public async Task<AppleTokens> ExchangeAsync(string code, string redirectUri, CancellationToken cancellationToken)
    {
        if (code.Length is 0 or > MaxCodeLength)
        {
            return new AppleTokens(null, null);
        }

        try
        {
            using var form = Form(new()
            {
                ["code"] = code,
                ["grant_type"] = "authorization_code",
                ["redirect_uri"] = redirectUri,
            });
            using var client = clients.CreateClient(AppleUrls.HttpClientName);
            using var response = await client.PostAsync(AppleUrls.Token, form, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new AppleTokens(null, null);
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new AppleTokens(null, null);
            }

            var refresh = JsonWebToken.String(document.RootElement, "refresh_token");
            return new AppleTokens(
                JsonWebToken.String(document.RootElement, "id_token"),
                refresh is { Length: > 0 and <= MaxRefreshTokenLength } ? refresh : null);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException || IsSecretFailure(exception))
        {
            return new AppleTokens(null, null);
        }
    }

    /// <summary>Revokes <paramref name="refreshToken"/> at Apple; true when Apple accepted it.</summary>
    public async Task<bool> RevokeAsync(string refreshToken, CancellationToken cancellationToken)
    {
        try
        {
            using var form = Form(new()
            {
                ["token"] = refreshToken,
                ["token_type_hint"] = "refresh_token",
            });
            using var client = clients.CreateClient(AppleUrls.HttpClientName);
            using var response = await client.PostAsync(AppleUrls.Revoke, form, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException || IsSecretFailure(exception))
        {
            return false;
        }
    }

    // The client secret is signed with the Sign in with Apple key; a key removed or replaced by something unreadable makes
    // that fail. It counts as a failed call, never as an error thrown up to the caller.
    private static bool IsSecretFailure(Exception exception) =>
        exception is CryptographicException or ArgumentException or InvalidOperationException or FormatException;

    private FormUrlEncodedContent Form(Dictionary<string, string> fields)
    {
        fields["client_id"] = secrets.Value.ServicesId!;
        fields["client_secret"] = clientSecret.Get();
        return new FormUrlEncodedContent(fields);
    }
}
