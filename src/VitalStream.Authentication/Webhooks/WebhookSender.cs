// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Posts a delivery: HTTPS through <see cref="WebhookConnector"/>, a fresh connection each time, no redirects, proxy,
/// cookies or trace headers, and the answer's body is never read. Not made by the HTTP client factory, whose logging would
/// write target addresses.
/// </summary>
public sealed class WebhookSender : IWebhookSender, IDisposable
{
    private const int MaxResponseHeadersKilobytes = 16;

    private readonly HttpClient client;

    private readonly WebhookOptions options;

    public WebhookSender(IOptions<WebhookOptions> options)
        : this(new WebhookConnector(Dns.GetHostAddressesAsync, options.Value.AllowsAddress), new SslClientAuthenticationOptions(), options.Value)
    {
    }

    // Tests pass a connector that reaches their own server, and its certificate.
    internal WebhookSender(WebhookConnector connector, SslClientAuthenticationOptions tls, WebhookOptions options)
    {
        this.options = options;
        client = new HttpClient(new SocketsHttpHandler
        {
            ConnectCallback = connector.ConnectAsync,
            SslOptions = tls,
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            PooledConnectionLifetime = TimeSpan.Zero,
            MaxResponseHeadersLength = MaxResponseHeadersKilobytes,
            MaxResponseDrainSize = 0,
            ActivityHeadersPropagator = null,
        })
        {
            Timeout = WebhookPolicy.Timeout,
        };
    }

    public async Task<WebhookSendResult> SendAsync(WebhookMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!WebhookUrl.TryNormalize(message.Url, out var url) || !options.AllowsPort(new Uri(url).Port))
        {
            return new WebhookSendResult(null, WebhookSendResult.Address);
        }

        using var request = Request(message, url);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return WebhookSendResult.FromStatus((int)response.StatusCode);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new WebhookSendResult(null, WebhookSendResult.Timeout);
        }
        catch (HttpRequestException exception)
        {
            return new WebhookSendResult(null, exception.InnerException is AddressRefusedException ? WebhookSendResult.Address : WebhookSendResult.Connection);
        }
        catch (IOException)
        {
            return new WebhookSendResult(null, WebhookSendResult.Connection);
        }
    }

    public void Dispose() => client.Dispose();

    private static HttpRequestMessage Request(WebhookMessage message, string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(message.Body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add("User-Agent", "VitalStream-Webhook/1");
        request.Headers.Add("X-VitalStream-Event", message.Event);
        request.Headers.Add("X-VitalStream-Delivery", message.DeliveryId.ToString("D", CultureInfo.InvariantCulture));
        request.Headers.Add("X-VitalStream-Timestamp", message.Timestamp);
        request.Headers.Add("X-VitalStream-Signature", message.Signature);
        return request;
    }
}
