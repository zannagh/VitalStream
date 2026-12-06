// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text;

namespace VitalStream.Client.Tests;

/// <summary>Answers requests in the test with made-up bodies and records what it was sent.</summary>
internal sealed class FakeServer(Func<HttpRequestMessage, string?, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
{
    public const string Origin = "https://vitalstream.test";

    /// <summary>Gets or sets the raw Retry-After value sent with a 429; none when null.</summary>
    public string? RetryAfter { get; set; }

    public List<(HttpMethod Method, string PathAndQuery, string? Authorization, string? Body)> Requests { get; } = [];

    public HttpClient Client() => new(this, disposeHandler: false);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, request.RequestUri!.PathAndQuery, request.Headers.Authorization?.ToString(), body));
        var (status, text) = answer(request, body);

        // As the real handlers do: the answer points to the request, whose address a followed redirect changes.
        var response = new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json"), RequestMessage = request };
        if (status == HttpStatusCode.TooManyRequests && RetryAfter is not null)
        {
            response.Headers.TryAddWithoutValidation("Retry-After", RetryAfter);
        }

        return response;
    }
}
