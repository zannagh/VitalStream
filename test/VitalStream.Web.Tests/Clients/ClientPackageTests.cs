// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Mvc.Testing;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Api;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using ApiCredential = VitalStream.Client.ApiCredential;
using ClientKey = VitalStream.Client.Records.ReceiverKey;
using ClientReceiver = VitalStream.Client.Webhooks.WebhookReceiver;
using ManagementKey = VitalStream.Client.Management.ManagementKey;
using RecordStatus = VitalStream.Client.Records.RecordStatus;
using TestKey = VitalStream.Web.Tests.Webhooks.ReceiverKey;
using VitalStreamClient = VitalStream.Client.VitalStreamClient;
using WebhookHeaders = VitalStream.Client.Webhooks.WebhookHeaders;
using WebhookManagementClient = VitalStream.Client.Management.WebhookManagementClient;
using WebhookSpec = VitalStream.Client.Management.WebhookSpec;

namespace VitalStream.Web.Tests.Clients;

/// <summary>The .NET client package against the real server, with made-up samples only.</summary>
[Trait("Db", "Postgres")]
public sealed class ClientPackageTests
{
    private static readonly Uri Origin = new(TestHost.PublicOrigin);

    [PostgresFact]
    public async Task TheReadClient_OpensWhatThePhoneUploaded()
    {
        await using var host = IdentityHost.Start();
        var account = await ApiReadFlows.AccountAsync(host);
        var (userId, _, phone) = account;
        var uuids = await ApiReadFlows.UploadAsync(host, userId, phone, 3);
        var (id, consumer) = await ApiReadFlows.ConsumerAsync(host, account, "activity");
        using var owned = consumer;
        using var http = Http(host);
        var client = new VitalStreamClient(http, Origin, ApiCredential.Parse(consumer.Credential), ClientKey.Parse(TestKey.Shared.PrivateText), userId);

        var me = await client.GetMeAsync();
        var samples = new List<VitalStream.Client.Records.OpenedRecord>();
        await foreach (var record in client.SamplesAsync(ApiReadFlows.StepType))
        {
            samples.Add(record);
        }

        var changes = await client.GetChangesAsync();
        Assert.Equal(id, me.CredentialId);
        Assert.Contains(await client.GetTypesAsync(), t => t.Type == ApiReadFlows.StepType);
        Assert.Equal(uuids.Order(), samples.Select(s => s.Record.Uuid).Order());
        Assert.All(samples.Concat(changes.Records), s => Assert.Equal(RecordStatus.Opened, s.Status));
        Assert.Equal(RecordStatus.Opened, (await client.GetSampleAsync(uuids[0]))!.Status);
    }

    [PostgresFact]
    public async Task AWebhookMadeByTheManagementClient_AndGrantedByThePhone_DeliversWhatTheReceiverChecksAndOpens()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (_, key) = await ManagementFlows.KeyAsync(stage.Browser, ["activity", "vitals"]);
        using var http = Http(stage.Host);
        var receiverKey = ClientKey.Parse(TestKey.Shared.PrivateText);
        var manager = new WebhookManagementClient(http, Origin, ManagementKey.Parse(key), receiverKey);

        var created = await manager.CreateAsync(new WebhookSpec("Synthetic hook", WebhookFlows.Url, receiverKey.PublicKey, ["activity"]));
        await stage.GrantAsync(created.Secret.Id, ["activity"]);
        var uuids = await stage.UploadAsync(2);
        await stage.DispatchAsync(created.Id);

        var message = Assert.Single(stage.Sender.Messages, m => m.Event == "records");
        var headers = new Dictionary<string, string>
        {
            [WebhookHeaders.Delivery] = message.DeliveryId.ToString(),
            [WebhookHeaders.Timestamp] = message.Timestamp,
            [WebhookHeaders.Signature] = message.Signature,
        };
        var receiver = new ClientReceiver(created.Secret, receiverKey, userId: stage.UserId);
        var received = receiver.Receive(name => headers.GetValueOrDefault(name), message.Body);
        Assert.Equal(uuids.Order(), received.Records.Select(r => r.Record.Uuid).Order());
        Assert.All(received.Records, r => Assert.Equal(RecordStatus.Opened, r.Status));
        headers[WebhookHeaders.Signature] = "v1=" + new string('0', 64);
        var forged = Assert.Throws<VitalStream.Client.Webhooks.WebhookRejectedException>(() => receiver.Receive(name => headers.GetValueOrDefault(name), message.Body));
        Assert.Equal(VitalStream.Client.Webhooks.WebhookRejection.WrongSignature, forged.Reason);
        Assert.Contains(await manager.ListAsync(), w => w.Id == created.Id);

        await manager.PauseAsync(created.Id);
        await manager.DeleteAsync(created.Id);
        Assert.DoesNotContain(await manager.ListAsync(), w => w.Id == created.Id);
    }

    private static HttpClient Http(IdentityHost host) =>
        host.Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, BaseAddress = Origin });
}
