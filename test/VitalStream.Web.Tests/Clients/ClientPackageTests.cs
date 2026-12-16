// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Mvc.Testing;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Api;
using VitalStream.Web.Tests.Identity;
using ApiCredential = VitalStream.Client.ApiCredential;
using ClientKey = VitalStream.Client.Records.ReceiverKey;
using RecordStatus = VitalStream.Client.Records.RecordStatus;
using TestKey = VitalStream.Web.Tests.Webhooks.ReceiverKey;
using VitalStreamClient = VitalStream.Client.VitalStreamClient;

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

    private static HttpClient Http(IdentityHost host) =>
        host.Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, BaseAddress = Origin });
}
