// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Api.ApiReadFlows;

namespace VitalStream.Web.Tests.Api;

/// <summary>The recorded pages have the shape the API answers with today; <c>VITALSTREAM_RECORD_WEBHOOK_VECTOR=1</c> records new ones.</summary>
[Trait("Db", "Postgres")]
public sealed class ApiVectorTests
{
    [PostgresFact]
    public async Task TheRecordedPages_HaveTheShapeOfLiveOnes()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        var (userId, _, phone) = account;
        using var owned = phone;
        await UploadAsync(host, userId, phone, 3, marker: "synthetic payload ");
        var (_, consumer) = await ConsumerAsync(host, account, "activity");
        using var c = consumer;
        var first = await OkAsync(consumer, SamplesPath(limit: 2));
        var second = await OkAsync(consumer, SamplesPath(limit: 2, cursor: first.GetProperty("nextCursor").GetString()));
        var live = new ApiVector(
            "Two synthetic pages of GET /api/v1/samples (VS1). payloads are the opened records in order. The private key is made up and opens nothing else.",
            ReceiverKey.Shared.PrivateText, StepType, [first.GetRawText(), second.GetRawText()], [.. WebhookDeliveryTests.Open(first), .. WebhookDeliveryTests.Open(second)]);
        if (Environment.GetEnvironmentVariable("VITALSTREAM_RECORD_WEBHOOK_VECTOR") == "1")
        {
            live.Save();
        }

        Assert.Equal(live.Pages.Select(Shape), ApiVector.Load().Pages.Select(Shape));
    }

    // API answers and webhook messages name the same fields, so one piece of code opens both.
    [Fact]
    public void TheEnvelope_IsThatOfAWebhookMessage()
    {
        using var page = JsonDocument.Parse(ApiVector.Load().Pages[0]);
        using var message = JsonDocument.Parse(WebhookVector.Load().Body);
        string[] Names(JsonElement element) => [.. element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

        foreach (var part in new Func<JsonElement, JsonElement>[]
        {
            e => e.GetProperty("keys"), e => e.GetProperty("keys").GetProperty("groups")[0], e => e.GetProperty("keys").GetProperty("dataKeys")[0],
            e => e.GetProperty("records").EnumerateArray().First(r => r.GetProperty("change").GetString() == "stored"),
        })
        {
            Assert.Equal(Names(part(page.RootElement)), Names(part(message.RootElement)));
        }
    }

    private static string Shape(string page)
    {
        using var document = JsonDocument.Parse(page);
        return string.Join(' ', Parts(document.RootElement, string.Empty).Distinct().Order(StringComparer.Ordinal));
    }

    private static IEnumerable<string> Parts(JsonElement element, string path) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(p => Parts(p.Value, path + "/" + p.Name)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(e => Parts(e, path + "[]")),
        _ => [path + ":" + element.ValueKind],
    };
}
