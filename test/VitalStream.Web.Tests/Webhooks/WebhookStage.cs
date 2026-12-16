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

/// <summary>A host whose deliveries are recorded and whose worker runs only when the test says so, with one account and a paired phone.</summary>
internal sealed class WebhookStage : IAsyncDisposable
{
    private WebhookStage(IdentityHost host, RecordingSender sender, Guid userId, Browser browser, SyntheticPhone phone)
    {
        (Host, Sender, UserId, Browser, Phone) = (host, sender, userId, browser, phone);
    }

    public IdentityHost Host { get; }

    public RecordingSender Sender { get; }

    public Guid UserId { get; }

    public Browser Browser { get; }

    public SyntheticPhone Phone { get; }

    public static async Task<WebhookStage> StartAsync()
    {
        var sender = new RecordingSender();
        var host = IdentityHost.Start(
            services => services.Replace(ServiceDescriptor.Singleton<IWebhookSender>(sender)),
            ("VitalStream:Webhooks:Deliver", "false"));
        var (userId, browser, phone) = await CredentialRotationTests.PairedAsync(host);
        return new WebhookStage(host, sender, userId, browser, phone);
    }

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
}
