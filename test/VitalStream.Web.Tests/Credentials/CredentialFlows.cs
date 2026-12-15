// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;

namespace VitalStream.Web.Tests.Credentials;

/// <summary>Accounts with keys, and credentials made through the web endpoints.</summary>
internal static class CredentialFlows
{
    /// <summary>An account whose phone holds the keys (phone setup done), signed in on the web.</summary>
    public static async Task<(Guid UserId, Browser Browser)> AccountAsync(IdentityHost host)
    {
        var (userId, browser, _, _) = await PhoneSetupFlows.ReadyAsync(host);
        return (userId, browser);
    }

    public static object Body(string[]? read = null, string[]? writes = null, string[]? consent = null, int? days = null, string name = "Synthetic consumer") =>
        new
        {
            name, readGroups = read ?? ["vitals"], writes, readsOwnWrites = false, consentedRestrictedTypes = consent, expiresInDays = days,
            publicKey = read is { Length: 0 } ? null : ReceiverKey.PublicText,
        };

    public static Task<HttpResponseMessage> CreateAsync(Browser browser, object? body = null) =>
        browser.PostAsync("/account/credentials", body ?? Body());

    /// <summary>Makes a credential and returns its id and the credential text shown once.</summary>
    public static async Task<(Guid Id, string Credential)> CreatedAsync(Browser browser, object? body = null)
    {
        using var response = await CreateAsync(browser, body);
        response.EnsureSuccessStatusCode();
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (created.GetProperty("id").GetGuid(), created.GetProperty("credential").GetString()!);
    }

    public static Task<HttpResponseMessage> RevokeAsync(Browser browser, Guid id, string reason = "routine") =>
        browser.PostAsync("/account/credentials/" + id + "/revoke", new { reason });

    /// <summary>The account's credential list as the web session sees it.</summary>
    public static async Task<JsonElement> ListedAsync(Browser browser)
    {
        using var response = await browser.GetAsync("/account/credentials");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static async Task<ApiCredential> RowAsync(IdentityHost host, Guid userId, Guid id)
    {
        await using var context = host.Contexts.For(userId);
        return await context.ApiCredentials.AsNoTracking().SingleAsync(c => c.Id == id);
    }

    /// <summary>What the server makes of a presented credential, as the API middleware asks it.</summary>
    public static async Task<CredentialAuthOutcome> AuthenticateAsync(IdentityHost host, string credential)
    {
        if (!ApiCredentialToken.TryParse(credential, out var id, out var secret))
        {
            return CredentialAuthOutcome.Unknown;
        }

        await using var scope = host.Factory.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<CredentialAuthenticator>().AuthenticateAsync(id, secret, CancellationToken.None)).Outcome;
    }

    /// <summary>The groups whose current key the client's private key opens.</summary>
    public static async Task<IReadOnlyList<string>> ReadableGroupsAsync(IdentityHost host, Guid userId, Guid id)
    {
        await using var context = host.Contexts.For(userId);
        var newest = (await context.GroupKeys.AsNoTracking().ToListAsync()).GroupBy(g => g.Group).Select(g => g.MaxBy(k => k.GroupEpoch)!).ToList();
        var opened = new List<string>();
        foreach (var wrap in await WrapsAsync(host, userId, id))
        {
            using var key = ReceiverKey.Shared.Open(wrap);
            if (newest.Any(g => g.Group == wrap.Group && g.GroupEpoch == wrap.GroupEpoch && g.PublicKey.SequenceEqual(GroupKeys.PublicKeyBytes(key))))
            {
                opened.Add(TypeGroupNames.NameOf(wrap.Group!.Value));
            }
        }

        return [.. opened.Order(StringComparer.Ordinal)];
    }

    // The secret starts after "vs_", the 32-hex id and "_"; base64url text may itself contain "_".
    public static string SecretText(string credential) => credential[(ApiCredentialToken.Prefix.Length + 33)..];

    public static byte[] Secret(string credential) => Base64Url.DecodeFromChars(SecretText(credential));

    public static async Task<List<KeyWrap>> WrapsAsync(IdentityHost host, Guid userId, Guid id)
    {
        await using var context = host.Contexts.For(userId);
        return await context.KeyWraps.AsNoTracking().Where(w => w.CredentialId == id).ToListAsync();
    }

    /// <summary>The grants the phone signed for a credential: the rows, and the wraps of group keys they carry.</summary>
    public static async Task<(List<CredentialGrantRow> Grants, List<CredentialGrantWrap> Wraps)> GrantedKeysAsync(IdentityHost host, Guid userId, Guid id)
    {
        await using var context = host.Contexts.For(userId);
        var grants = await context.CredentialGrants.AsNoTracking().Where(g => g.CredentialId == id).ToListAsync();
        var ids = grants.Select(g => g.Id).ToList();
        return (grants, await context.CredentialGrantWraps.AsNoTracking().Where(w => ids.Contains(w.GrantId)).ToListAsync());
    }

    /// <summary>Puts the rows of <see cref="GrantedKeysAsync"/> back, as a database restored from a backup would.</summary>
    public static async Task RestoreGrantedKeysAsync(IdentityHost host, Guid userId, (List<CredentialGrantRow> Grants, List<CredentialGrantWrap> Wraps) backup)
    {
        await using var context = host.Contexts.For(userId);
        context.CredentialGrants.AddRange(backup.Grants);
        context.CredentialGrantWraps.AddRange(backup.Wraps);
        await context.SaveChangesAsync();
    }
}
