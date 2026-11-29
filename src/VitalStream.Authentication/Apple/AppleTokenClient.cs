// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Exchanges an authorization code at <see cref="AppleUrls.Token"/> for the identity token. The code is single use and
/// valid for five minutes on Apple's side; anything but a success with an id_token yields null. The access and refresh
/// tokens in the response are not kept.
/// </summary>
public sealed class AppleTokenClient(IHttpClientFactory clients, AppleClientSecret clientSecret, IOptions<AppleSecrets> secrets)
{
    /// <summary>Codes are short; anything longer than this is not one.</summary>
    public const int MaxCodeLength = 512;

    public async Task<string?> ExchangeAsync(string code, string redirectUri, CancellationToken cancellationToken)
    {
        if (code.Length is 0 or > MaxCodeLength)
        {
            return null;
        }

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = secrets.Value.ServicesId!,
            ["client_secret"] = clientSecret.Get(),
            ["code"] = code,
            ["grant_type"] = "authorization_code",
            ["redirect_uri"] = redirectUri,
        });
        try
        {
            using var client = clients.CreateClient(AppleUrls.HttpClientName);
            using var response = await client.PostAsync(AppleUrls.Token, form, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
            return document.RootElement.ValueKind == JsonValueKind.Object ? JsonWebToken.String(document.RootElement, "id_token") : null;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException)
        {
            return null;
        }
    }
}
