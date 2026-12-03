// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using static VitalStream.Web.Tests.Webhooks.WebhookFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>
/// The recorded delivery has the shape the server sends today. To record a new one (after a deliberate format change),
/// run this class with <c>VITALSTREAM_RECORD_WEBHOOK_VECTOR=1</c>.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class WebhookVectorTests
{
    [PostgresFact]
    public async Task TheRecordedDelivery_HasTheShapeOfALiveOne()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (_, secret) = await CreatedAsync(stage.Browser, "activity", "vitals");
        var gone = await stage.UploadAsync(1, marker: "synthetic deleted ");
        await stage.UploadAsync(2, marker: "synthetic payload ");
        await stage.UploadAsync(1, "vitals", Api.ApiReadFlows.HeartType, "synthetic payload of another group, longer than one padding bucket of 64 bytes ");
        await using (var context = stage.Host.Contexts.For(stage.UserId))
        {
            await context.Samples.Where(s => s.Uuid == gone[0]).ExecuteUpdateAsync(u => u.SetProperty(s => s.DeletedAt, stage.Host.Clock.Now));
        }

        await stage.RunAsync();
        var message = Assert.Single(stage.Sender.Messages);
        var live = new WebhookVector(
            "One synthetic webhook delivery (VS1). body is the exact request body; payloads are the opened stored records in order. The secret and the receiver's private key are made up and open nothing else.",
            secret, ReceiverKey.Shared.PrivateText, message.DeliveryId.ToString(), message.Timestamp, message.Signature, Encoding.UTF8.GetString(message.Body), [.. WebhookDeliveryTests.Open(stage.Body(0))]);
        if (Environment.GetEnvironmentVariable("VITALSTREAM_RECORD_WEBHOOK_VECTOR") == "1")
        {
            live.Save();
        }

        Assert.Equal(Shape(JsonDocument.Parse(live.Body).RootElement), Shape(JsonDocument.Parse(WebhookVector.Load().Body).RootElement));
    }

    private static SortedSet<string> Shape(JsonElement element, string path = "") => element.ValueKind switch
    {
        JsonValueKind.Object => [.. element.EnumerateObject().SelectMany(p => Shape(p.Value, path + "/" + p.Name))],
        JsonValueKind.Array => [.. element.EnumerateArray().SelectMany(e => Shape(e, path + "[]"))],
        _ => [path + ":" + element.ValueKind],
    };
}
