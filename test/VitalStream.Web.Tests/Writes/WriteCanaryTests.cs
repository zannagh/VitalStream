// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary>
/// Writes, right and wrong, with all log levels on: the value, the idempotency key and the consumer's text never reach
/// a log line, a span or a response.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class WriteCanaryTests
{
    private const double Value = 61.2345678;

    private const string Key = "canary-7f3e9b1d";

    [PostgresFact]
    public async Task WriteValuesAndKeys_LeaveNoTraceInLogsSpansOrResponses()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var responses = new StringBuilder();

        using var queued = await PostAsync(consumer, Request(Key, BodyMass, flows.NowUs, Value, "kg"));
        Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
        responses.Append(await queued.Content.ReadAsStringAsync());
        responses.Append(await (await PostAsync(consumer, Request(Key, BodyMass, flows.NowUs, Value + 1, "kg"))).Content.ReadAsStringAsync());
        responses.Append(await (await PostAsync(consumer, Request(Key + "x", BodyMass, flows.NowUs, Value * 100, "kg"))).Content.ReadAsStringAsync());
        responses.Append(await (await PostAsync(consumer, Request(Key + "y", BodyMass, flows.NowUs, Value, "canary-unit"))).Content.ReadAsStringAsync());
        var id = (await JsonAsync(queued)).GetProperty("id").GetGuid();
        responses.Append(await (await consumer.SendAsync(HttpMethod.Get, "/api/v1/writes/" + id)).Content.ReadAsStringAsync());
        await host.Factory.DisposeAsync();

        foreach (var marker in new[] { "61.234", "6123.4", Key, "canary-unit" })
        {
            Assert.DoesNotContain(marker, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(marker, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(marker, responses.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("/api/v1/writes", host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task MissingOrMalformedFields_AreUnprocessable()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        object[] bodies =
        [
            new { type = BodyMass, startUs = flows.NowUs, endUs = flows.NowUs, value = 70, unit = "kg" },
            new { idempotencyKey = "k", startUs = flows.NowUs, endUs = flows.NowUs, value = 70, unit = "kg" },
            new { idempotencyKey = "k", type = BodyMass, endUs = flows.NowUs, value = 70, unit = "kg" },
            new { idempotencyKey = "k", type = BodyMass, startUs = flows.NowUs, endUs = flows.NowUs, unit = "kg" },
            new { idempotencyKey = "bad key", type = BodyMass, startUs = flows.NowUs, endUs = flows.NowUs, value = 70, unit = "kg" },
        ];

        foreach (var body in bodies)
        {
            using var response = await PostAsync(consumer, body);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        }
    }
}
