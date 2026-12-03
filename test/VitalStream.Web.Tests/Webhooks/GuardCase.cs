// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Web.Tests.Credentials;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>One webhook brought into one <see cref="GuardState"/>, with its genuine rows kept for putting back.</summary>
internal sealed class GuardCase
{
    private readonly WebhookStage stage;

    private GuardCase(WebhookStage stage, Guid hook, Webhook row, RestoredRows key, ReceiverKey receiver) =>
        (this.stage, Hook, Row, Key, Receiver) = (stage, hook, row, key, receiver);

    public Guid Hook { get; }

    /// <summary>Gets the webhook's row as it was while it was fine.</summary>
    public Webhook Row { get; }

    /// <summary>Gets its live key's rows as they were while it was fine.</summary>
    public RestoredRows Key { get; }

    public ReceiverKey Receiver { get; }

    public static async Task<GuardCase> MakeAsync(WebhookStage stage, GuardState state, SyntheticConsumer agent, Guid leakable, SyntheticConsumer leakableAgent)
    {
        var receiver = ReceiverKey.Shared;
        var (hook, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        var former = (await WebhookFlows.RowsAsync(stage.Host, stage.UserId, hook)).Credential.Id;
        var oldHook = (await WebhookFlows.RowsAsync(stage.Host, stage.UserId, hook)).Webhook;
        var oldKey = await RestoredRows.CopyAsync(stage.Host, stage.UserId, former);
        if (state == GuardState.FewerGroups)
        {
            var body = await ReissueAsync(agent, ["activity", "vitals"], change: true);
            Assert.Equal(System.Net.HttpStatusCode.OK, (await SendAsync(agent, HttpMethod.Post, $"{ApiPath}/{hook}/rotate", body)).Status);
        }
        else if (state == GuardState.Leaked)
        {
            receiver = new ReceiverKey();
            var (credentialId, wraps) = await SealAsync(leakableAgent, receiver, "activity");
            var set = await SendAsync(leakableAgent, HttpMethod.Post, $"{ApiPath}/{hook}/rotate", new { publicKey = receiver.Text, credentialId, wraps });
            Assert.Equal(System.Net.HttpStatusCode.OK, set.Status);
        }
        else
        {
            await WebhookFlows.RotatedAsync(stage.Browser, hook);
        }

        var (row, credential) = await WebhookFlows.RowsAsync(stage.Host, stage.UserId, hook);
        var made = new GuardCase(stage, hook, row, await RestoredRows.CopyAsync(stage.Host, stage.UserId, credential.Id), receiver);
        if (state == GuardState.FewerGroups)
        {
            await made.HideAsync();
            await oldKey.PutBackAsync(stage.Host);
            await made.AddHookAsync(oldHook);
        }

        await made.SpoilAsync(state, former, leakable);
        return made;
    }

    /// <summary>Puts the genuine rows back, as they were while the webhook was fine.</summary>
    public async Task PutBackAsync()
    {
        await HideAsync();
        await Key.PutBackAsync(stage.Host);
        await AddHookAsync(Row);
    }

    public async Task HideAsync()
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        var id = Key.Credential.Id;
        await context.WebhookDeliveries.Where(d => d.WebhookId == Hook).ExecuteDeleteAsync();
        await context.Webhooks.Where(h => h.Id == Hook).ExecuteDeleteAsync();
        await context.Notices.Where(n => n.CredentialId == id).ExecuteUpdateAsync(u => u.SetProperty(n => n.CredentialId, (Guid?)null));
        await context.KeyWraps.Where(k => k.CredentialId == id).ExecuteDeleteAsync();
        await context.ApiCredentials.Where(c => c.Id == id).ExecuteDeleteAsync();
    }

    private async Task AddHookAsync(Webhook row)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        context.Webhooks.Add(new Webhook
        {
            Id = row.Id, UserId = row.UserId, CredentialId = row.CredentialId, Url = row.Url, SealedSigningKey = row.SealedSigningKey, StartSeq = row.StartSeq,
            Cursor = row.Cursor, CaughtUpAt = row.CaughtUpAt, CreatedAt = row.CreatedAt, CreatedBy = row.CreatedBy, RowMac = row.RowMac,
        });
        await context.SaveChangesAsync();
    }

    private async Task SpoilAsync(GuardState state, Guid former, Guid leakable)
    {
        var anchors = stage.Host.Factory.Services.GetService(typeof(VitalStream.Authentication.Keys.ManifestAnchors)) as VitalStream.Authentication.Keys.ManifestAnchors;
        switch (state)
        {
            case GuardState.PutBack:
                (await WebhookFlows.DeleteAsync(stage.Browser, Hook, "leaked")).EnsureSuccessStatusCode();
                await PutBackAsync();
                break;
            case GuardState.Swapped:
                await DbAsync(c => c.Webhooks.Where(h => h.Id == Hook).ExecuteUpdateAsync(u => u.SetProperty(h => h.CredentialId, former)));
                break;
            case GuardState.Revoked:
                (await CredentialFlows.RevokeAsync(stage.Browser, Key.Credential.Id)).EnsureSuccessStatusCode();
                await PutBackAsync();
                break;
            case GuardState.Leaked:
                await HideAsync();
                (await CredentialFlows.RevokeAsync(stage.Browser, leakable, "leaked")).EnsureSuccessStatusCode();
                await PutBackAsync();
                break;
            case GuardState.Paused:
                (await stage.Browser.PostAsync($"/account/webhooks/{Hook}/pause", new { })).EnsureSuccessStatusCode();
                await DbAsync(c => c.Webhooks.Where(h => h.Id == Hook).ExecuteUpdateAsync(u => u.SetProperty(h => h.State, WebhookState.Active)));
                break;
            case GuardState.LostAnchor:
                anchors!.MarkLost();
                break;
            case GuardState.BadScopes:
                var id = Key.Credential.Id;
                await DbAsync(c => c.Database.ExecuteSqlAsync($"UPDATE api_credentials SET scopes = ARRAY[NULL]::text[] WHERE id = {id}"));
                break;
        }
    }

    private async Task DbAsync(Func<VitalStreamDbContext, Task<int>> change)
    {
        await using var context = stage.Host.Contexts.For(stage.UserId);
        Assert.NotEqual(0, await change(context));
    }
}
