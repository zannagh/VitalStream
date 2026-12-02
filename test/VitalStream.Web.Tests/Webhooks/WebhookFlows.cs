// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Webhooks made through the web endpoints, and what their secrets open.</summary>
internal static class WebhookFlows
{
    public const string Url = "https://hooks.example.test/in";

    public static object Body(params string[] groups) => new { name = "Synthetic hook", url = Url, groups };

    public static async Task<(Guid Id, string Secret)> CreatedAsync(Browser browser, params string[] groups)
    {
        using var response = await browser.PostAsync("/account/webhooks", Body(groups.Length == 0 ? ["vitals"] : groups));
        return await IssuedAsync(response);
    }

    public static async Task<(Guid Id, string Secret)> RotatedAsync(Browser browser, Guid id)
    {
        using var response = await browser.PostAsync($"/account/webhooks/{id}/rotate", new { });
        return await IssuedAsync(response);
    }

    public static Task<HttpResponseMessage> DeleteAsync(Browser browser, Guid id, string reason = "routine") =>
        browser.PostAsync($"/account/webhooks/{id}/delete", new { reason });

    public static async Task<JsonElement> ListedAsync(Browser browser)
    {
        using var response = await browser.GetAsync("/account/webhooks");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static async Task<string?> StateAsync(Browser browser, Guid id) =>
        (await ListedAsync(browser)).EnumerateArray().Single(h => h.GetProperty("id").GetGuid() == id).GetProperty("state").GetString();

    public static async Task<(Webhook Webhook, ApiCredential Credential)> RowsAsync(IdentityHost host, Guid userId, Guid id)
    {
        await using var context = host.Contexts.For(userId);
        var webhook = await context.Webhooks.AsNoTracking().SingleAsync(h => h.Id == id);
        return (webhook, await context.ApiCredentials.AsNoTracking().SingleAsync(c => c.Id == webhook.CredentialId));
    }

    public static async Task<bool> MayDeliverAsync(IdentityHost host, Guid userId, Guid id)
    {
        var (webhook, credential) = await RowsAsync(host, userId, id);
        await using var context = host.Contexts.For(userId);
        var epoch = await context.Users.Select(u => u.KeyEpoch).SingleAsync();
        return host.Factory.Services.GetRequiredService<WebhookGate>().Allows(webhook, credential, epoch);
    }

    public static Guid CredentialId(string secret) => Guid.ParseExact(secret.AsSpan(WebhookToken.Prefix.Length, 32), "N");

    public static byte[] SecretBytes(string secret) => Base64Url.DecodeFromChars(secret.AsSpan(WebhookToken.Prefix.Length + 33));

    /// <summary>Every (group, epoch) whose stored wrap the secret opens.</summary>
    public static async Task<List<(TypeGroup Group, int Epoch)>> OpenedAsync(IdentityHost host, Guid userId, Guid id, string secret)
    {
        var (_, credential) = await RowsAsync(host, userId, id);
        await using var context = host.Contexts.For(userId);
        var wraps = await context.KeyWraps.AsNoTracking().Where(w => w.CredentialId == credential.Id).ToListAsync();
        using var access = CredentialAccessKey.OpenWithSecret(
            CredentialKeyRows.AccessHeader(credential),
            SecretBytes(secret),
            new WrappedKey(null, credential.AccessWrapNonce!, credential.AccessWrapCiphertext!));
        var opened = new List<(TypeGroup, int)>();
        foreach (var wrap in wraps)
        {
            using var key = CredentialKeyRows.OpenGroupWrap(access, wrap);
            opened.Add((wrap.Group!.Value, wrap.GroupEpoch!.Value));
        }

        return opened;
    }

    private static async Task<(Guid Id, string Secret)> IssuedAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (created.GetProperty("id").GetGuid(), created.GetProperty("secret").GetString()!);
    }
}
