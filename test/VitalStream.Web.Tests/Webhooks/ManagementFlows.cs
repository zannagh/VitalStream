// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Webhooks;
using VitalStream.Crypto.Wraps;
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

    /// <summary>What an agent does: opens its group keys with its private key and seals them to a receiver, for a new credential id.</summary>
    public static async Task<(Guid CredentialId, List<object> Wraps)> SealAsync(SyntheticConsumer agent, ReceiverKey receiver, params string[] groups)
    {
        var keys = (await SendAsync(agent, HttpMethod.Get, ApiPath + "/keys")).Body;
        var (user, own, epoch) = (keys.GetProperty("userId").GetGuid(), keys.GetProperty("credentialId").GetGuid(), keys.GetProperty("keyEpoch").GetInt64());
        var credentialId = Guid.NewGuid();
        var wraps = new List<object>();
        foreach (var held in keys.GetProperty("groups").EnumerateArray().Where(g => groups.Contains(g.GetProperty("group").GetString())))
        {
            var (group, groupEpoch, wrapId) = (held.GetProperty("group").GetString()!, held.GetProperty("groupEpoch").GetInt64(), Guid.NewGuid());
            using var groupKey = ReceiverKey.Shared.Open(
                new WrapHeader(user, held.GetProperty("wrapId").GetGuid(), epoch), own, group, groupEpoch,
                held.GetProperty("enc").GetBytesFromBase64(), held.GetProperty("ciphertext").GetBytesFromBase64(), exportable: true);
            var sealedKey = ReceiverWraps.Seal(groupKey, receiver.PublicBytes, new WrapHeader(user, wrapId, epoch), credentialId, group, groupEpoch);
            wraps.Add(new { wrapId, group, groupEpoch, enc = sealedKey.EncapsulatedKey, ciphertext = sealedKey.Ciphertext });
        }

        return (credentialId, wraps);
    }

    /// <summary>A request body for a new webhook, sealed by the agent to the shared receiver.</summary>
    public static async Task<object> BodyAsync(SyntheticConsumer agent, params string[] groups)
    {
        var (credentialId, wraps) = await SealAsync(agent, ReceiverKey.Shared, groups);
        return new { name = "Synthetic hook", url = WebhookFlows.Url, publicKey = ReceiverKey.PublicText, groups, credentialId, wraps };
    }

    /// <summary>A request body for a new secret.</summary>
    public static async Task<object> ReissueAsync(SyntheticConsumer agent, string[] groups, bool change = false)
    {
        var (credentialId, wraps) = await SealAsync(agent, ReceiverKey.Shared, groups);
        return new { publicKey = ReceiverKey.PublicText, groups = change ? groups : null, credentialId, wraps };
    }

    /// <summary>A webhook made through the API.</summary>
    public static async Task<(Guid Id, string Secret)> HookAsync(SyntheticConsumer consumer, params string[] groups)
    {
        var (status, body) = await SendAsync(consumer, HttpMethod.Post, ApiPath, await BodyAsync(consumer, groups));
        Assert.Equal(HttpStatusCode.OK, status);
        return (body.GetProperty("id").GetGuid(), body.GetProperty("secret").GetString()!);
    }

    public static string AsApiCredential(string key) => ApiCredentialToken.Prefix + key[ManagementToken.Prefix.Length..];
}
