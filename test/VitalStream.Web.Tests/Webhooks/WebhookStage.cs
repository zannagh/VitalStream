// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Web.Tests.Api;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>
/// A host whose deliveries are recorded and whose worker runs only when the test says so, with one account and its phone:
/// made by phone setup, whose phone grants each hook it is told of, unless the stage is server-keyed.
/// </summary>
internal sealed class WebhookStage : IAsyncDisposable
{
    // The account's phone and what it has listed; null on a server-keyed stage.
    private readonly ApiAccount? account;

    private WebhookStage(IdentityHost host, RecordingSender sender, Guid userId, Browser browser, SyntheticPhone phone, ApiAccount? account)
    {
        (Host, Sender, UserId, Browser, Phone, this.account) = (host, sender, userId, browser, phone, account);
    }

    public IdentityHost Host { get; }

    public RecordingSender Sender { get; }

    public Guid UserId { get; }

    public Browser Browser { get; }

    public SyntheticPhone Phone { get; }

    /// <summary>A stage whose account was made by phone setup: its phone holds the keys and grants each hook.</summary>
    public static async Task<WebhookStage> StartAsync()
    {
        var (host, sender) = Started();
        var account = await ApiReadFlows.AccountAsync(host);
        return new WebhookStage(host, sender, account.UserId, account.Browser, account.Phone, account);
    }

    /// <summary>A stage whose account's server holds the keys, for what only such an account does.</summary>
    public static async Task<WebhookStage> ServerKeyedAsync()
    {
        var (host, sender) = Started();
        var (userId, browser, phone) = await CredentialRotationTests.PairedAsync(host);
        return new WebhookStage(host, sender, userId, browser, phone, account: null);
    }

    /// <summary>
    /// A hook of <paramref name="groups"/> (vitals unless named) made on the web; on a phone-keyed stage the phone then grants
    /// its credential those groups, with wraps of the keys it holds for the hook's receiver key.
    /// </summary>
    public async Task<(Guid Id, string Secret)> CreatedAsync(params string[] groups)
    {
        var made = await WebhookFlows.CreatedAsync(Browser, groups);
        await GrantAsync(WebhookFlows.CredentialId(made.Secret), groups.Length == 0 ? ["vitals"] : groups);
        return made;
    }

    /// <summary>
    /// On a phone-keyed stage, the phone grants <paramref name="credentialId"/> <paramref name="groups"/> for
    /// <paramref name="days"/> days, a year unless named, so tests that move the clock on weeks see the hook, not the
    /// grant, run out. A reader's grant may not outlive its key.
    /// </summary>
    public async Task GrantAsync(Guid credentialId, IReadOnlyList<string> groups, int days = 365)
    {
        if (account is not null)
        {
            await account.GrantAsync(Host, credentialId, groups, days);
        }
    }

    /// <summary>The phone rotates its keys: every group one epoch up, and every grant waits to be given again.</summary>
    public Task RotateKeysAsync() =>
        (account ?? throw new InvalidOperationException("A server-keyed stage has no phone keys to rotate.")).RotateAsync(Host);

    /// <summary>The phone turns context data on or off, in its next manifest.</summary>
    public Task SetContextAsync(bool on) =>
        (account ?? throw new InvalidOperationException("A server-keyed stage has no phone to turn context data on.")).SetContextAsync(Host, on);

    public Task<int> RunAsync() => Host.Factory.Services.GetRequiredService<WebhookWorker>().RunOnceAsync(CancellationToken.None);

    /// <summary>One attempt for one hook, as a second worker would make it.</summary>
    public async Task<bool> DispatchAsync(Guid webhookId)
    {
        await using var scope = Host.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<WebhookDispatcher>().RunAsync(UserId, webhookId, CancellationToken.None);
    }

    public Task<Guid[]> UploadAsync(int count, string group = "activity", string type = ApiReadFlows.StepType, string marker = "synthetic") =>
        ApiReadFlows.UploadAsync(Host, UserId, Phone, count, group, type, marker);

    public JsonElement Body(int index)
    {
        using var document = JsonDocument.Parse(Sender.Messages[index].Body);
        return document.RootElement.Clone();
    }

    public async Task<List<WebhookDelivery>> LogAsync()
    {
        await using var context = Host.Contexts.For(UserId);
        return await context.WebhookDeliveries.AsNoTracking().OrderBy(d => d.CreatedAt).ToListAsync();
    }

    public ValueTask DisposeAsync() => Host.DisposeAsync();

    private static (IdentityHost Host, RecordingSender Sender) Started()
    {
        var sender = new RecordingSender();
        var host = IdentityHost.Start(
            services => services.Replace(ServiceDescriptor.Singleton<IWebhookSender>(sender)),
            ("VitalStream:Webhooks:Deliver", "false"));
        return (host, sender);
    }
}
