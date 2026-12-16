// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Webhooks;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Management keys and requests made with them.</summary>
internal static class ManagementFlows
{
    public const string ApiPath = "/api/v1/webhooks";

    public static async Task<(Guid Id, string Key)> KeyAsync(Browser browser, string[] groups, bool manage = true, bool deliveries = true, int? hours = null)
    {
        using var response = await browser.PostAsync("/account/management-keys", new { name = "Synthetic agent", manage, readDeliveries = deliveries, groups, confirmedGroups = groups, expiresInHours = hours, publicKey = ReceiverKey.PublicText });
        response.EnsureSuccessStatusCode();
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (created.GetProperty("id").GetGuid(), created.GetProperty("credential").GetString()!);
    }

    public static async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(SyntheticConsumer consumer, HttpMethod method, string path, object? body = null)
    {
        using var response = await consumer.SendAsync(method, path, r => r.Content = body is null ? null : JsonContent.Create(body));
        var text = await response.Content.ReadAsStringAsync();
        if (text.Length == 0)
        {
            return (response.StatusCode, default);
        }

        using var document = JsonDocument.Parse(text);
        return (response.StatusCode, document.RootElement.Clone());
    }

    /// <summary>A request body for a new webhook. The account's phone holds the keys, so the agent seals nothing.</summary>
    public static object Body(params string[] groups) => new { name = "Synthetic hook", url = WebhookFlows.Url, publicKey = ReceiverKey.PublicText, groups };

    /// <summary>A request body for a new secret, which every webhook refuses.</summary>
    public static object Reissue() => new { publicKey = ReceiverKey.PublicText, credentialId = Guid.NewGuid(), wraps = Array.Empty<object>() };

    /// <summary>A webhook made through the API.</summary>
    public static async Task<(Guid Id, string Secret)> HookAsync(SyntheticConsumer consumer, params string[] groups)
    {
        var (status, body) = await SendAsync(consumer, HttpMethod.Post, ApiPath, Body(groups));
        Assert.Equal(HttpStatusCode.OK, status);
        return (body.GetProperty("id").GetGuid(), body.GetProperty("secret").GetString()!);
    }

    public static string AsApiCredential(string key) => ApiCredentialToken.Prefix + key[ManagementToken.Prefix.Length..];
}
