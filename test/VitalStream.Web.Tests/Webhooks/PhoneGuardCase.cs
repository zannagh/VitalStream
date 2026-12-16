// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Web.Tests.Credentials;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>
/// One hook of a phone-keyed account, granted by its phone, brought into one <see cref="GuardState"/> that such an account
/// can reach, with its genuine rows (the hook, its key and the phone's grant) kept for putting back. Such an owner neither
/// rolls a hook's secret nor deletes one as leaked (both take the server's keys): it is put back after a routine deletion,
/// and swapped onto the key of another hook the phone granted, whose own row is gone.
/// </summary>
internal sealed class PhoneGuardCase
{
    private readonly WebhookStage stage;

    private readonly ApiCredential credential;

    private readonly (List<CredentialGrantRow> Grants, List<CredentialGrantWrap> Wraps) granted;

    private PhoneGuardCase(WebhookStage stage, Webhook row, ApiCredential credential, (List<CredentialGrantRow> Grants, List<CredentialGrantWrap> Wraps) granted) =>
        (this.stage, Row, this.credential, this.granted) = (stage, row, credential, granted);

    public Guid Hook => Row.Id;

    /// <summary>Gets the id of the hook's key.</summary>
    public Guid CredentialId => credential.Id;

    /// <summary>Gets the hook's row as it was while it was fine.</summary>
    public Webhook Row { get; }

    public static async Task<PhoneGuardCase> MakeAsync(WebhookStage stage, GuardState state)
    {
        var (hook, _) = await stage.CreatedAsync("activity");
        var other = state == GuardState.Swapped ? WebhookFlows.CredentialId((await stage.CreatedAsync("activity")).Secret) : Guid.Empty;
        var (row, credential) = await WebhookFlows.RowsAsync(stage.Host, stage.UserId, hook);
        var made = new PhoneGuardCase(stage, row, credential, await CredentialFlows.GrantedKeysAsync(stage.Host, stage.UserId, credential.Id));
        Assert.NotEmpty(made.granted.Wraps);
        await made.SpoilAsync(state, other);
        return made;
    }

    /// <summary>Puts the genuine rows back, as they were while the hook was fine.</summary>
    public async Task PutBackAsync()
    {
        await HideAsync();
        await using var context = stage.Host.Contexts.For(stage.UserId);
        context.ApiCredentials.Add(credential);
        context.Webhooks.Add(Row);
        await context.SaveChangesAsync();
        await CredentialFlows.RestoreGrantedKeysAsync(stage.Host, stage.UserId, granted);
    }

    private async Task HideAsync()
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        var id = credential.Id;
        var grants = await context.CredentialGrants.Where(g => g.CredentialId == id).Select(g => g.Id).ToListAsync();
        await context.WebhookDeliveries.Where(d => d.WebhookId == Hook).ExecuteDeleteAsync();
        await context.Webhooks.Where(h => h.Id == Hook).ExecuteDeleteAsync();
        await context.Notices.Where(n => n.CredentialId == id).ExecuteUpdateAsync(u => u.SetProperty(n => n.CredentialId, (Guid?)null));
        await context.CredentialGrantWraps.Where(w => grants.Contains(w.GrantId)).ExecuteDeleteAsync();
        await context.CredentialGrants.Where(g => g.CredentialId == id).ExecuteDeleteAsync();
        await context.KeyWraps.Where(k => k.CredentialId == id).ExecuteDeleteAsync();
        await context.ApiCredentials.Where(c => c.Id == id).ExecuteDeleteAsync();
    }

    private async Task SpoilAsync(GuardState state, Guid other)
    {
        switch (state)
        {
            case GuardState.PutBack:
                (await WebhookFlows.DeleteAsync(stage.Browser, Hook)).EnsureSuccessStatusCode();
                await PutBackAsync();
                break;
            case GuardState.Swapped:
                // A key holds one hook: the other hook's row goes first, leaving its granted key free to point at.
                await DbAsync(c => c.Webhooks.Where(h => h.CredentialId == other).ExecuteDeleteAsync());
                await DbAsync(c => c.Webhooks.Where(h => h.Id == Hook).ExecuteUpdateAsync(u => u.SetProperty(h => h.CredentialId, other)));
                break;
            case GuardState.Revoked:
                (await CredentialFlows.RevokeAsync(stage.Browser, credential.Id)).EnsureSuccessStatusCode();
                await PutBackAsync();
                break;
            case GuardState.Paused:
                (await stage.Browser.PostAsync($"/account/webhooks/{Hook}/pause", new { })).EnsureSuccessStatusCode();
                await DbAsync(c => c.Webhooks.Where(h => h.Id == Hook).ExecuteUpdateAsync(u => u.SetProperty(h => h.State, WebhookState.Active)));
                break;
            case GuardState.LostAnchor:
                ((ManifestAnchors)stage.Host.Factory.Services.GetService(typeof(ManifestAnchors))!).MarkLost();
                break;
            case GuardState.BadScopes:
                var id = credential.Id;
                await DbAsync(c => c.Database.ExecuteSqlAsync($"UPDATE api_credentials SET scopes = ARRAY[NULL]::text[] WHERE id = {id}"));
                break;
            case GuardState.Healthy:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(state), state, "Not a state a phone-keyed hook reaches without a management key.");
        }
    }

    private async Task DbAsync(Func<VitalStreamDbContext, Task<int>> change)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        Assert.NotEqual(0, await change(context));
    }
}
