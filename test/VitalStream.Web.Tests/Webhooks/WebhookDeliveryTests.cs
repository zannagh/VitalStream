// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Tests;
using VitalStream.Crypto.DataKeys;
using VitalStream.Crypto.Payload;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Api;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

[Trait("Db", "Postgres")]
public sealed class WebhookDeliveryTests
{
    [PostgresFact]
    public async Task NewRecords_ArriveSealed_AndTheSecretOpensThem()
    {
        await using var stage = await WebhookStage.StartAsync();
        await stage.UploadAsync(1, marker: "before the hook");
        var (id, secret) = await CreatedAsync(stage.Browser, "activity");
        var uuids = await stage.UploadAsync(3, marker: "marker-in-plaintext-");
        await stage.UploadAsync(2, "vitals", ApiReadFlows.HeartType);

        Assert.Equal(1, await stage.RunAsync());

        var body = stage.Body(0);
        Assert.Equal(uuids.Order(), body.GetProperty("records").EnumerateArray().Select(r => r.GetProperty("uuid").GetGuid()).Order());
        Assert.DoesNotContain("marker-in-plaintext-", Encoding.UTF8.GetString(stage.Sender.Messages[0].Body), StringComparison.Ordinal);
        Assert.Equal(["marker-in-plaintext-0", "marker-in-plaintext-1", "marker-in-plaintext-2"], Open(body, secret).Order(StringComparer.Ordinal));
        Assert.Equal(["activity"], body.GetProperty("keys").GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("group").GetString()));
        Assert.Equal(id, body.GetProperty("webhookId").GetGuid());
        Assert.Equal(0, await stage.RunAsync());
    }

    [PostgresFact]
    public async Task TheSignature_IsMadeWithTheKeyOfTheSecret()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (_, secret) = await CreatedAsync(stage.Browser, "activity");
        await stage.UploadAsync(1);
        await stage.RunAsync();

        var message = Assert.Single(stage.Sender.Messages);
        var key = WebhookSigningKey.Derive(SecretBytes(secret), CredentialId(secret));
        var signed = Encoding.ASCII.GetBytes($"{message.DeliveryId:D}.{message.Timestamp}.").Concat(message.Body).ToArray();
        Assert.Equal("v1=" + Convert.ToHexStringLower(HMACSHA256.HashData(key, signed)), message.Signature);
        Assert.Equal(stage.Host.Clock.Now.ToUnixTimeSeconds().ToString(), message.Timestamp);
    }

    [PostgresFact]
    public async Task ADeletedRecord_ArrivesAsDeleted_WithoutItsData()
    {
        await using var stage = await WebhookStage.StartAsync();
        await CreatedAsync(stage.Browser, "activity");
        var uuids = await stage.UploadAsync(1);
        await stage.RunAsync();
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            await context.Samples.ExecuteUpdateAsync(u => u.SetProperty(s => s.DeletedAt, stage.Host.Clock.Now));
        }

        await stage.RunAsync();

        var record = Assert.Single(stage.Body(1).GetProperty("records").EnumerateArray());
        Assert.Equal("deleted", record.GetProperty("change").GetString());
        Assert.Equal(uuids[0], record.GetProperty("uuid").GetGuid());
        Assert.False(record.TryGetProperty("ciphertext", out _));
        Assert.Empty(stage.Body(1).GetProperty("keys").GetProperty("groups").EnumerateArray());
    }

    [PostgresFact]
    public async Task ManyRecords_AreSplit_InOrder_WithoutGapsOrRepeats()
    {
        await using var stage = await WebhookStage.StartAsync();
        await CreatedAsync(stage.Browser, "activity");
        var uuids = await stage.UploadAsync(WebhookPolicy.MaxRecords + 5);
        while (await stage.RunAsync() > 0)
        {
        }

        Assert.Equal(2, stage.Sender.Messages.Count);
        var sent = Enumerable.Range(0, 2).SelectMany(i => stage.Body(i).GetProperty("records").EnumerateArray()).Select(r => r.GetProperty("uuid").GetGuid()).ToList();
        Assert.Equal(uuids.Order(), sent.Order());
    }

    [PostgresFact]
    public async Task AfterAGroupRotation_NewRecordsStillOpen()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (_, secret) = await CreatedAsync(stage.Browser, "activity");
        var (leaked, _) = await CreatedAsync(stage.Browser, "activity");
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(stage.Browser, leaked, "leaked")).StatusCode);
        await stage.UploadAsync(1, marker: "after rotation ");

        await stage.RunAsync();

        Assert.Equal(["after rotation 0"], Open(stage.Body(0), secret));
        Assert.Equal(2, Assert.Single(stage.Body(0).GetProperty("keys").GetProperty("groups").EnumerateArray()).GetProperty("groupEpoch").GetInt32());
    }

    [PostgresFact]
    public async Task ATamperedPausedOrDeletedHook_SendsNothing()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (tampered, _) = await CreatedAsync(stage.Browser, "activity");
        var (paused, _) = await CreatedAsync(stage.Browser, "activity");
        var (deleted, _) = await CreatedAsync(stage.Browser, "activity");
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            await context.Webhooks.Where(h => h.Id == tampered).ExecuteUpdateAsync(u => u.SetProperty(h => h.Url, "https://evil.example.test/"));
        }

        await stage.Browser.PostAsync($"/account/webhooks/{paused}/pause", new { });
        await DeleteAsync(stage.Browser, deleted);
        await stage.UploadAsync(1);

        Assert.Equal(0, await stage.RunAsync());
        Assert.Empty(stage.Sender.Messages);
    }

    [PostgresFact]
    public async Task Logs_NeverHoldTheSecretTheAddressOrTheBody()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (_, secret) = await CreatedAsync(stage.Browser, "activity");
        await stage.UploadAsync(1);
        stage.Sender.Answer = new WebhookSendResult(null, WebhookSendResult.Connection);
        await stage.RunAsync();

        var logs = stage.Host.Logs.Text;
        Assert.DoesNotContain(secret[(WebhookToken.Prefix.Length + 33)..], logs, StringComparison.Ordinal);
        Assert.DoesNotContain("hooks.example.test", logs, StringComparison.Ordinal);
        Assert.DoesNotContain(stage.Sender.Messages[0].Signature[3..], logs, StringComparison.Ordinal);
    }

    // What a receiver does with the secret and nothing else.
    internal static List<string> Open(JsonElement body, string secret)
    {
        var keys = body.GetProperty("keys");
        var (user, credential) = (keys.GetProperty("userId").GetGuid(), keys.GetProperty("credentialId").GetGuid());
        var epoch = keys.GetProperty("keyEpoch").GetInt64();
        using var access = CredentialAccessKey.OpenWithSecret(
            new WrapHeader(user, credential, epoch),
            SecretBytes(secret),
            new WrappedKey(null, keys.GetProperty("accessNonce").GetBytesFromBase64(), keys.GetProperty("accessCiphertext").GetBytesFromBase64()));
        return [.. body.GetProperty("records").EnumerateArray().Where(r => r.GetProperty("change").GetString() == "stored").Select(record =>
        {
            var dataKey = keys.GetProperty("dataKeys").EnumerateArray().Single(k => k.GetProperty("id").GetGuid() == record.GetProperty("dataKeyId").GetGuid());
            var (group, groupEpoch) = (dataKey.GetProperty("group").GetString()!, dataKey.GetProperty("groupEpoch").GetInt32());
            var wrap = keys.GetProperty("groups").EnumerateArray().Single(g => g.GetProperty("group").GetString() == group && g.GetProperty("groupEpoch").GetInt32() == groupEpoch);
            using var groupKey = access.UnwrapGroupKey(
                new WrapHeader(user, wrap.GetProperty("wrapId").GetGuid(), epoch), credential, group, groupEpoch,
                new WrappedKey(null, wrap.GetProperty("nonce").GetBytesFromBase64(), wrap.GetProperty("ciphertext").GetBytesFromBase64()));
            using var opened = DataKeySealer.Open(
                groupKey, new DataKeyContext(user, group, groupEpoch),
                new SealedDataKey(dataKey.GetProperty("enc").GetBytesFromBase64(), dataKey.GetProperty("wrapped").GetBytesFromBase64(), dataKey.GetProperty("commitTag").GetBytesFromBase64()));
            var aad = new SampleAad(
                user, record.GetProperty("uuid").GetGuid(), record.GetProperty("type").GetString()!, record.GetProperty("startUs").GetInt64(),
                record.GetProperty("endUs").GetInt64(), record.GetProperty("sourceId").GetGuid(), record.GetProperty("payloadVersion").GetInt32());
            return Encoding.UTF8.GetString(SamplePayloadCipher.Open(
                opened, aad, [.. record.GetProperty("nonce").GetBytesFromBase64(), .. record.GetProperty("ciphertext").GetBytesFromBase64()]));
        })];
    }
}
