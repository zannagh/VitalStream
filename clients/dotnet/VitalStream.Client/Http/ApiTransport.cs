// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization.Metadata;

namespace VitalStream.Client.Http;

/// <summary>Sends requests under /api/v1 with the bearer token, and retries a 429 with a growing delay.</summary>
internal sealed class ApiTransport(HttpClient http, Uri baseAddress, string token, VitalStreamClientOptions? options)
{
    private readonly string root = BaseAddress.ApiRoot(baseAddress);
    private readonly VitalStreamClientOptions settings = options ?? new VitalStreamClientOptions();

    public async Task<T> GetAsync<T>(string path, JsonTypeInfo<T> type, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null, cancellationToken).ConfigureAwait(false);
        return await ReadAsync(response, type, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TResult> SendJsonAsync<TBody, TResult>(
        HttpMethod method, string path, TBody body, JsonTypeInfo<TBody> bodyType, JsonTypeInfo<TResult> type, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(method, path, () => JsonContent.Create(body, bodyType), cancellationToken).ConfigureAwait(false);
        return await ReadAsync(response, type, cancellationToken).ConfigureAwait(false);
    }

    public async Task<T> SendEmptyAsync<T>(
        HttpMethod method, string path, JsonTypeInfo<T> type, CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? headers = null)
    {
        using var response = await SendAsync(method, path, null, cancellationToken, headers).ConfigureAwait(false);
        return await ReadAsync(response, type, cancellationToken).ConfigureAwait(false);
    }

    public async Task SendEmptyAsync(HttpMethod method, string path, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(method, path, null, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, JsonTypeInfo<T> type, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync(type, cancellationToken).ConfigureAwait(false)
            ?? throw new VitalStreamApiException(response.StatusCode, "VitalStream answered with an empty body.");

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, Func<HttpContent>? content, CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? headers = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, root + path) { Content = content?.Invoke() };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            foreach (var (name, value) in headers ?? new Dictionary<string, string>())
            {
                request.Headers.Add(name, value);
            }

            var response = await SendOnceAsync(request, method, path, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            using (response)
            {
                if (response.StatusCode != HttpStatusCode.TooManyRequests || attempt >= settings.MaxRetries)
                {
                    var body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                    throw Failure(method, path, response.StatusCode, body.Length == 0);
                }

                await settings.Sleep(settings.DelayFor(attempt, response.Headers.RetryAfter?.Delta), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // A network failure, or an answer from another address than asked (the HTTP client followed a redirect), becomes a
    // VitalStreamApiException without status; a cancellation stays one.
    private async Task<HttpResponseMessage> SendOnceAsync(HttpRequestMessage request, HttpMethod method, string path, CancellationToken cancellationToken)
    {
        var asked = request.RequestUri;
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            throw new VitalStreamApiException(default, NoAnswer(method, path), exception);
        }

        if (response.RequestMessage?.RequestUri is { } answered && answered != asked)
        {
            response.Dispose();
            throw new VitalStreamApiException(default, NoAnswer(method, path) + " It was redirected; redirects are refused.");
        }

        return response;
    }

    private static string NoAnswer(HttpMethod method, string path) =>
        string.Create(CultureInfo.InvariantCulture, $"No answer from VitalStream to {method} /api/v1/{path.Split('?')[0]}.");

    private static VitalStreamApiException Failure(HttpMethod method, string path, HttpStatusCode status, bool emptyBody)
    {
        var shown = path.Split('?')[0];
        var message = string.Create(CultureInfo.InvariantCulture, $"VitalStream answered {(int)status} to {method} /api/v1/{shown}.");
        return status == HttpStatusCode.Gone && shown == "changes"
            ? new ChangeCursorExpiredException(message)
            : new VitalStreamApiException(status, message) { EmptyBody = emptyBody };
    }
}
