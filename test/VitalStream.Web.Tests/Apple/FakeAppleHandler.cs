// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using VitalStream.Authentication.Apple;

namespace VitalStream.Web.Tests.Apple;

/// <summary>Answers the host's calls to Apple from <see cref="FakeApple"/>; anything else is a 404.</summary>
internal sealed class FakeAppleHandler(FakeApple apple) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.GetLeftPart(UriPartial.Path);
        if (request.Method == HttpMethod.Get && url == AppleUrls.Keys)
        {
            apple.KeyFetches++;
            return apple.KeysUnavailable
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(apple.Jwks()) };
        }

        if (request.Method == HttpMethod.Post && url == AppleUrls.Token)
        {
            var form = await FormAsync(request, cancellationToken);
            apple.TokenRequests.Enqueue(form);
            var idToken = form.TryGetValue("code", out var code) ? apple.Redeem(code) : null;
            return idToken is null
                ? new HttpResponseMessage(HttpStatusCode.BadRequest)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        access_token = "synthetic", token_type = "Bearer", expires_in = 3600, id_token = idToken, refresh_token = FakeApple.RefreshTokenFor(code!),
                    })),
                };
        }

        if (request.Method == HttpMethod.Post && url == AppleUrls.Revoke)
        {
            apple.RevokeRequests.Enqueue(await FormAsync(request, cancellationToken));
            if (apple.OnRevoke is { } onRevoke)
            {
                await onRevoke();
            }

            return new HttpResponseMessage(apple.RevokeFails ? HttpStatusCode.BadRequest : HttpStatusCode.OK);
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static async Task<Dictionary<string, string>> FormAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        (await request.Content!.ReadAsStringAsync(cancellationToken))
            .Split('&')
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => Uri.UnescapeDataString(pair[0]), pair => Uri.UnescapeDataString(pair[1].Replace('+', ' ')), StringComparer.Ordinal);
}
