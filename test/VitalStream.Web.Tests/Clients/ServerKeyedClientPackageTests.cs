// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Mvc.Testing;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using ClientKey = VitalStream.Client.Records.ReceiverKey;
using ClientReceiver = VitalStream.Client.Webhooks.WebhookReceiver;
using ManagementKey = VitalStream.Client.Management.ManagementKey;
using RecordStatus = VitalStream.Client.Records.RecordStatus;
using TestKey = VitalStream.Web.Tests.Webhooks.ReceiverKey;
using WebhookHeaders = VitalStream.Client.Webhooks.WebhookHeaders;
using WebhookManagementClient = VitalStream.Client.Management.WebhookManagementClient;
using WebhookSpec = VitalStream.Client.Management.WebhookSpec;

namespace VitalStream.Web.Tests.Clients;

/// <summary>The management client on an account whose server holds the keys: it seals the group keys the server wrapped for it. It goes with the server-keyed core.</summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedClientPackageTests
{
    private static readonly Uri Origin = new(TestHost.PublicOrigin);

    [PostgresFact]
    public async Task AWebhookMadeByTheManagementClient_DeliversWhatTheReceiverOpens()
    {
        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (_, key) = await ManagementFlows.KeyAsync(stage.Browser, ["activity", "vitals"]);
        using var http = Http(stage.Host);
        var manager = new WebhookManagementClient(http, Origin, ManagementKey.Parse(key), ClientKey.Parse(TestKey.Shared.PrivateText));
        var receiverKey = ClientKey.Generate();

        var created = await manager.CreateAsync(new WebhookSpec("Synthetic hook", WebhookFlows.Url, receiverKey.PublicKey, ["activity"]));
        var uuids = await stage.UploadAsync(2);
        await stage.DispatchAsync(created.Id);

        var message = Assert.Single(stage.Sender.Messages, m => m.Event == "records");
        var headers = new Dictionary<string, string>
        {
            [WebhookHeaders.Delivery] = message.DeliveryId.ToString(),
            [WebhookHeaders.Timestamp] = message.Timestamp,
            [WebhookHeaders.Signature] = message.Signature,
        };
        var received = new ClientReceiver(created.Secret, receiverKey, userId: stage.UserId).Receive(name => headers.GetValueOrDefault(name), message.Body);
        Assert.Equal(uuids.Order(), received.Records.Select(r => r.Record.Uuid).Order());
        Assert.All(received.Records, r => Assert.Equal(RecordStatus.Opened, r.Status));
        Assert.Contains(await manager.ListAsync(), w => w.Id == created.Id);

        await manager.PauseAsync(created.Id);
        await manager.DeleteAsync(created.Id);
        Assert.DoesNotContain(await manager.ListAsync(), w => w.Id == created.Id);
    }

    private static HttpClient Http(IdentityHost host) =>
        host.Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, BaseAddress = Origin });
}
