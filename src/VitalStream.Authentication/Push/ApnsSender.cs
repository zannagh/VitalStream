// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Push;

/// <summary>
/// Sends a silent background notification through Apple's HTTP/2 gateway: <c>POST /3/device/{token}</c> with the provider
/// token, <c>apns-push-type: background</c>, priority 5, the app's topic, and the fixed body
/// <c>{"aps":{"content-available":1},"w":1}</c>. The hint carries nothing about the write: the phone fetches it over its
/// own authenticated sync. A 410, or a 400 for a bad token, means the token is gone.
/// </summary>
public sealed class ApnsSender(IHttpClientFactory clients, ApnsToken token, IOptions<ApnsOptions> options, IOptions<ApnsSecrets> secrets) : IPushHintSender
{
    public const string HttpClientName = "apns";

    public const string Body = """{"aps":{"content-available":1},"w":1}""";

    public const string ProductionHost = "https://api.push.apple.com";

    public const string SandboxHost = "https://api.sandbox.push.apple.com";

    public async Task<PushResult> SendAsync(string deviceToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, (options.Value.UseSandbox ? SandboxHost : ProductionHost) + "/3/device/" + deviceToken)
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            Content = new StringContent(Body, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("bearer", token.Get());
        request.Headers.Add("apns-push-type", "background");
        request.Headers.Add("apns-priority", "5");
        request.Headers.Add("apns-topic", secrets.Value.Topic);
        using var response = await clients.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
        if (response.IsSuccessStatusCode)
        {
            return PushResult.Sent;
        }

        if (response.StatusCode == HttpStatusCode.Gone)
        {
            return PushResult.TokenGone;
        }

        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            var reason = await response.Content.ReadAsStringAsync(cancellationToken);
            return reason.Contains("\"BadDeviceToken\"", StringComparison.Ordinal) ? PushResult.TokenGone : PushResult.Failed;
        }

        return PushResult.Failed;
    }
}
