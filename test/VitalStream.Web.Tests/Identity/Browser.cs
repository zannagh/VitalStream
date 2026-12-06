// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Tests.Identity;

/// <summary>
/// One browser: keeps its cookies by hand (so a test can read, plant or drop them) and sends the instance's own Origin
/// unless told otherwise.
/// </summary>
internal sealed class Browser(HttpClient client) : IDisposable
{
    private readonly Dictionary<string, string> cookies = new(StringComparer.Ordinal);

    private readonly Dictionary<string, string> lastSetCookie = new(StringComparer.Ordinal);

    /// <summary>Gets or sets the session cookie's value, or null.</summary>
    public string? Session
    {
        get => Cookie(SessionPolicy.CookieName);
        set => SetCookie(SessionPolicy.CookieName, value);
    }

    /// <summary>Gets the last Set-Cookie line for the session cookie, with its attributes.</summary>
    public string? LastSetCookie => LastSetCookieFor(SessionPolicy.CookieName);

    public string? Origin { get; set; } = TestHost.PublicOrigin;

    /// <summary>Gets headers sent with every request, such as an antiforgery token.</summary>
    public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? Cookie(string name) => cookies.GetValueOrDefault(name);

    public string? LastSetCookieFor(string name) => lastSetCookie.GetValueOrDefault(name);

    public void SetCookie(string name, string? value)
    {
        if (value is null)
        {
            cookies.Remove(name);
        }
        else
        {
            cookies[name] = value;
        }
    }

    public Task<HttpResponseMessage> PostAsync(string path, object? body = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body ?? new JsonObject()) };
        return SendAsync(request);
    }

    public Task<HttpResponseMessage> PutAsync(string path, object body) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(body) });

    public Task<HttpResponseMessage> PostContentAsync(string path, HttpContent content) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = content });

    public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(new HttpRequestMessage(HttpMethod.Get, path));

    public Task<HttpResponseMessage> DeleteAsync(string path) => SendAsync(new HttpRequestMessage(HttpMethod.Delete, path));

    /// <summary>Posts a form the way a browser submits one.</summary>
    public Task<HttpResponseMessage> PostFormAsync(string path, IEnumerable<KeyValuePair<string, string>> fields)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(fields) };
        return SendAsync(request);
    }

    /// <summary>Posts and returns the JSON body, failing the test unless the request succeeded.</summary>
    public async Task<JsonElement> PostForJsonAsync(string path, object? body = null)
    {
        using var response = await PostAsync(path, body);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public void Dispose() => client.Dispose();

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
    {
        using (request)
        {
            if (cookies.Count > 0)
            {
                request.Headers.Add("Cookie", string.Join("; ", cookies.Select(c => $"{c.Key}={c.Value}")));
            }

            foreach (var (name, value) in Headers)
            {
                request.Headers.Add(name, value);
            }

            if (Origin is not null && request.Method != HttpMethod.Get)
            {
                request.Headers.Add("Origin", Origin);
            }

            var response = await client.SendAsync(request);
            Remember(response);
            return response;
        }
    }

    private void Remember(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var lines))
        {
            return;
        }

        foreach (var line in lines)
        {
            var pair = line.Split(';')[0];
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            var name = pair[..equals];
            var value = pair[(equals + 1)..];
            lastSetCookie[name] = line;
            SetCookie(name, value.Length == 0 ? null : value);
        }
    }
}
