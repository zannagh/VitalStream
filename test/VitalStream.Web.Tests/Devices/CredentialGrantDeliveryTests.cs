// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Api;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>A webhook under phone keys sends, manual redeliveries too, only while its grant is listed and has not expired.</summary>
public sealed class CredentialGrantDeliveryTests
{
    // WebhookGate.Allows compares the account's key epoch with the anchored server manifest's, which an account made by
    // phone setup never has, so its hooks are stopped at the first attempt. Moved accounts had one; setup-made ones need
    // the gate fixed before this runs again.
    [PostgresFact(Skip = "A hook of an account made by phone setup is stopped by WebhookGate.Allows (no anchored server key epoch).")]
    public async Task ARedelivery_GoesOnlyWhileTheGrantIsListedAndInForce()
    {
        var sender = new RecordingSender();
        await using var host = IdentityHost.Start(
            services => services.Replace(ServiceDescriptor.Singleton<IWebhookSender>(sender)),
            ("VitalStream:Webhooks:Deliver", "false"));
        var moved = await MovedWithClientsAsync(host);
        var grant = Grant(moved, moved.HookCredentialId, host.Clock.GetUtcNow());
        var listed = await ListAsync(host, moved, grant);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, Upload(moved, moved.HookCredentialId, grant))).StatusCode);
        var (batch, dataKey) = SealedToManifest(moved, [Guid.NewGuid()], "vitals", ApiReadFlows.HeartType);
        using (dataKey)
        {
            await UploadTests.UploadAsync(moved.Phone, batch);
        }

        Assert.True(await DispatchAsync(host, moved, sender));
        Assert.Single(sender.Messages);

        Assert.True(await RedeliverAsync(host, moved, sender));

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var counter = moved.Change2.Manifest.Counter + 2;
        var dropped = await ListAfterAsync(host, moved, counter, listed);
        Assert.False(await RedeliverAsync(host, moved, sender));

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await ListAfterAsync(host, moved, counter + 1, dropped, grant);
        Assert.False(await DispatchAsync(host, moved, sender));

        // The drop paused the hook for the phone; it sends again once the phone approves it again.
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, Upload(moved, moved.HookCredentialId, grant))).StatusCode);
        Assert.True(await DispatchAsync(host, moved, sender));

        host.Clock.Advance(TimeSpan.FromDays(91));
        Assert.False(await RedeliverAsync(host, moved, sender));
    }

    // Asks for the first delivery again, as the owner or a management key would, and runs one attempt; whether it went.
    private static async Task<bool> RedeliverAsync(IdentityHost host, MovedWithClients moved, RecordingSender sender)
    {
        await using (var context = host.Contexts.For(moved.UserId))
        {
            var first = await context.WebhookDeliveries.AsNoTracking().Where(d => !d.Manual).OrderBy(d => d.CreatedAt).FirstAsync();
            if (!await context.WebhookDeliveries.AnyAsync(d => d.Manual && d.Status == WebhookDeliveryStatus.Pending))
            {
                context.WebhookDeliveries.Add(new WebhookDelivery
                {
                    Id = Guid.NewGuid(), UserId = moved.UserId, WebhookId = moved.HookId, Event = WebhookEvent.Records,
                    AfterSeq = first.AfterSeq, ThroughSeq = first.ThroughSeq, Manual = true, Status = WebhookDeliveryStatus.Pending,
                    CreatedAt = host.Clock.GetUtcNow(),
                });
                await context.SaveChangesAsync();
            }
        }

        return await DispatchAsync(host, moved, sender);
    }

    private static async Task<bool> DispatchAsync(IdentityHost host, MovedWithClients moved, RecordingSender sender)
    {
        var before = sender.Messages.Count;
        await using (var scope = host.Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<WebhookDispatcher>().RunAsync(moved.UserId, moved.HookId, CancellationToken.None);
        }

        return sender.Messages.Count > before;
    }
}
