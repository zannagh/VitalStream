// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Tests.Identity;

/// <summary>
/// One browser: keeps the session cookie by hand (so a test can read, plant or drop it) and sends the instance's own
/// Origin unless told otherwise.
/// </summary>
internal sealed class Browser(HttpClient client) : IDisposable
{
    private const string Prefix = SessionPolicy.CookieName + "=";

    /// <summary>Gets or sets the session cookie's value, or null.</summary>
    public string? Session { get; set; }

    /// <summary>Gets the last Set-Cookie line for the session cookie, with its attributes.</summary>
    public string? LastSetCookie { get; private set; }

    public string? Origin { get; set; } = TestHost.PublicOrigin;

    public Task<HttpResponseMessage> PostAsync(string path, object? body = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body ?? new JsonObject()) };
        return SendAsync(request);
    }

    public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(new HttpRequestMessage(HttpMethod.Get, path));

    public Task<HttpResponseMessage> DeleteAsync(string path) => SendAsync(new HttpRequestMessage(HttpMethod.Delete, path));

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
            if (Session is not null)
            {
                request.Headers.Add("Cookie", Prefix + Session);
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

        foreach (var line in lines.Where(l => l.StartsWith(Prefix, StringComparison.Ordinal)))
        {
            LastSetCookie = line;
            var value = line[Prefix.Length..].Split(';')[0];
            Session = value.Length == 0 ? null : value;
        }
    }
}
