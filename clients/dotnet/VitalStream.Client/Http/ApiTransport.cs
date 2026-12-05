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
    private readonly string root = baseAddress.AbsoluteUri.TrimEnd('/') + "/api/v1/";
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

    public async Task<T> SendEmptyAsync<T>(HttpMethod method, string path, JsonTypeInfo<T> type, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(method, path, null, cancellationToken).ConfigureAwait(false);
        return await ReadAsync(response, type, cancellationToken).ConfigureAwait(false);
    }

    public async Task SendEmptyAsync(HttpMethod method, string path, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(method, path, null, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, JsonTypeInfo<T> type, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync(type, cancellationToken).ConfigureAwait(false)
            ?? throw new VitalStreamApiException(response.StatusCode, "VitalStream answered with an empty body.");

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, Func<HttpContent>? content, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, root + path) { Content = content?.Invoke() };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            using (response)
            {
                if (response.StatusCode != HttpStatusCode.TooManyRequests || attempt >= settings.MaxRetries)
                {
                    throw Failure(method, path, response.StatusCode);
                }

                await Task.Delay(Delay(response, attempt), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static VitalStreamApiException Failure(HttpMethod method, string path, HttpStatusCode status)
    {
        var shown = path.Split('?')[0];
        var message = string.Create(CultureInfo.InvariantCulture, $"VitalStream answered {(int)status} to {method} /api/v1/{shown}.");
        return status == HttpStatusCode.Gone && shown == "changes" ? new ChangeCursorExpiredException(message) : new VitalStreamApiException(status, message);
    }

    private TimeSpan Delay(HttpResponseMessage response, int attempt)
    {
        var named = response.Headers.RetryAfter?.Delta;
        var grown = settings.FirstRetryDelay * Math.Pow(2, attempt);
        var delay = named ?? grown;
        return delay > settings.MaxRetryDelay ? settings.MaxRetryDelay : delay;
    }
}
