// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Writes;

namespace VitalStream.Web.Tests.Credentials;

/// <summary>An API consumer: sends its bearer credential, no cookies and no Origin.</summary>
internal sealed class SyntheticConsumer(IdentityHost host, string credential) : IDisposable
{
    private readonly HttpClient client = host.Factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        HandleCookies = false,
        BaseAddress = new Uri(TestHost.PublicOrigin),
    });

    public string Credential { get; set; } = credential;

    /// <summary>Gets, for a write client of a phone-keyed account, the key that signs its writes; disposed with the consumer.</summary>
    public WriteSigner? Writer { get; init; }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, Action<HttpRequestMessage>? adjust = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (Credential.Length > 0)
        {
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Credential);
        }

        adjust?.Invoke(request);
        return await client.SendAsync(request);
    }

    public Task<HttpResponseMessage> MeAsync() => SendAsync(HttpMethod.Get, "/api/v1/me");

    public async Task<JsonElement> MeJsonAsync()
    {
        using var response = await MeAsync();
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public async Task<List<string>> ReadableGroupsAsync() =>
        [.. (await MeJsonAsync()).GetProperty("readableGroups").EnumerateArray().Select(g => g.GetString()!)];

    public void Dispose()
    {
        client.Dispose();
        Writer?.Dispose();
    }
}
