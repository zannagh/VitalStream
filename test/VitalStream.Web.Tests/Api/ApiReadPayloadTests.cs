// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.ApiReads;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Api.ApiReadFlows;

namespace VitalStream.Web.Tests.Api;

/// <summary>
/// Payloads open with the credential's own keys, also of group epochs before a rotation; an oversized ciphertext is
/// not loaded, one that does not open says so without failing the page, and decrypted payloads reach no log or span.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ApiReadPayloadTests
{
    private const string Marker = "vscanary4k8wq";

    [PostgresFact]
    public async Task OversizedOrChangedCiphertext_IsReportedPerRow()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await AccountAsync(host);
        using var owned = phone;
        var uuids = await UploadAsync(host, userId, phone, 3);
        await using (var context = host.Contexts.For(userId))
        {
            var big = new byte[ApiReadLimits.MaxCiphertextBytes + 1];
            await context.Samples.Where(s => s.Uuid == uuids[0]).ExecuteUpdateAsync(u => u.SetProperty(s => s.Ciphertext, big));
            var changed = (await context.Samples.AsNoTracking().SingleAsync(s => s.Uuid == uuids[1])).Ciphertext!;
            changed[0] ^= 0x01;
            await context.Samples.Where(s => s.Uuid == uuids[1]).ExecuteUpdateAsync(u => u.SetProperty(s => s.Ciphertext, changed));
        }

        var (_, consumer) = await ConsumerAsync(host, browser, "activity");
        using var c = consumer;
        var samples = (await OkAsync(consumer, SamplesPath())).GetProperty("samples").EnumerateArray().ToList();

        Assert.Equal(["TooLarge", "Unreadable", "Ok"], samples.Select(s => s.GetProperty("payloadStatus").GetString()));
        Assert.Equal([null, null, "synthetic2"], samples.Select(s => s.GetProperty("payload").GetString()));
        Assert.Equal("TooLarge", (await OkAsync(consumer, "/api/v1/samples/" + uuids[0])).GetProperty("payloadStatus").GetString());
    }

    [PostgresFact]
    public async Task LargePayloads_ReadUpToTheUploadCap_AndPagesHoldWhatTheirChargePaysFor()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await AccountAsync(host);
        using var owned = phone;
        var uuids = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToArray();
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, uuids, payload: i => Marker + i + new string('x', i == 0 ? 60_000 : 20_000));
        using (dataKey)
        {
            await UploadTests.UploadAsync(phone, batch);
        }

        var (_, consumer) = await ConsumerAsync(host, browser, "activity");
        using var c = consumer;
        var first = await OkAsync(consumer, SamplesPath(limit: 3));
        var second = await OkAsync(consumer, SamplesPath(limit: 3, cursor: first.GetProperty("nextCursor").GetString()));
        var pages = new[] { first, second }.Select(p => p.GetProperty("samples").EnumerateArray().ToList()).ToList();

        // The first sample costs all eight units of the smallest charge, the others three each.
        Assert.Equal([1, 2], pages.Select(p => p.Count));
        Assert.All(pages.SelectMany(p => p), s => Assert.Equal("Ok", s.GetProperty("payloadStatus").GetString()));
        Assert.Equal(uuids, pages.SelectMany(p => p).Select(s => s.GetProperty("uuid").GetGuid()));
        Assert.Null(second.GetProperty("nextCursor").GetString());
        Assert.Equal("Ok", (await OkAsync(consumer, "/api/v1/samples/" + uuids[0])).GetProperty("payloadStatus").GetString());
    }

    [PostgresFact]
    public async Task MisSizedNonceOrDataKey_ReadsAsUnreadable()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await AccountAsync(host);
        using var owned = phone;
        var uuids = await UploadAsync(host, userId, phone, 2);
        var other = await UploadAsync(host, userId, phone, 1);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Samples.Where(s => s.Uuid == uuids[0]).ExecuteUpdateAsync(u => u.SetProperty(s => s.Nonce, new byte[1024]));
            var keyId = await context.Samples.Where(s => s.Uuid == other[0]).Select(s => s.DataKeyId).SingleAsync();
            await context.DataKeys.Where(k => k.Id == keyId).ExecuteUpdateAsync(u => u.SetProperty(k => k.WrappedDek, new byte[1024]));
        }

        var (_, consumer) = await ConsumerAsync(host, browser, "activity");
        using var c = consumer;
        var samples = (await OkAsync(consumer, SamplesPath())).GetProperty("samples").EnumerateArray()
            .ToDictionary(s => s.GetProperty("uuid").GetGuid(), s => s.GetProperty("payloadStatus").GetString());

        Assert.Equal("Unreadable", samples[uuids[0]]);
        Assert.Equal("Ok", samples[uuids[1]]);
        Assert.Equal("Unreadable", samples[other[0]]);
    }

    [PostgresFact]
    public async Task SamplesOfEarlierGroupEpochs_StillOpen_AfterARotation()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await AccountAsync(host);
        using var owned = phone;
        var (_, consumer) = await ConsumerAsync(host, browser, "activity");
        using var c = consumer;
        var before = await UploadAsync(host, userId, phone, 1, marker: "before");
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/groups/activity/rotate")).StatusCode);
        var after = await UploadAsync(host, userId, phone, 1, marker: "after");

        var samples = (await OkAsync(consumer, SamplesPath())).GetProperty("samples").EnumerateArray().ToList();

        Assert.Equal(before.Concat(after).Order(), samples.Select(s => s.GetProperty("uuid").GetGuid()).Order());
        Assert.Equal(["after0", "before0"], samples.Select(s => s.GetProperty("payload").GetString()).Order(StringComparer.Ordinal));
    }

    [PostgresFact]
    public async Task DecryptedPayloadsAndCursors_ReachNoLogOrSpan()
    {
        await using var host = IdentityHost.Start(("Logging:LogLevel:Default", "Trace"), ("Logging:LogLevel:Microsoft.AspNetCore", "Trace"));
        var (userId, browser, phone) = await AccountAsync(host);
        using var owned = phone;
        var uuids = await UploadAsync(host, userId, phone, 2, marker: Marker);
        var (_, consumer) = await ConsumerAsync(host, browser, "activity");
        using var c = consumer;
        var responses = new StringBuilder();

        var page = await OkAsync(consumer, SamplesPath(limit: 1));
        var changes = await OkAsync(consumer, ChangesPath(limit: 1));
        responses.Append(page).Append(changes);
        responses.Append(await OkAsync(consumer, SamplesPath(limit: 1, cursor: page.GetProperty("nextCursor").GetString())));
        responses.Append(await OkAsync(consumer, ChangesPath(cursor: changes.GetProperty("nextCursor").GetString())));
        responses.Append(await OkAsync(consumer, "/api/v1/samples/" + uuids[1]));
        responses.Append(await OkAsync(consumer, "/api/v1/types")).Append(await OkAsync(consumer, "/api/v1/sync-status"));
        await host.Factory.DisposeAsync();

        Assert.Contains(Marker, responses.ToString(), StringComparison.Ordinal);
        foreach (var text in new[] { Marker, page.GetProperty("nextCursor").GetString()!, changes.GetProperty("nextCursor").GetString()! })
        {
            Assert.DoesNotContain(text, host.Logs.Text, StringComparison.Ordinal);
            Assert.DoesNotContain(text, host.Spans.Text, StringComparison.Ordinal);
        }

        Assert.Contains("/api/v1/samples", host.Logs.Text, StringComparison.Ordinal);
        Assert.Contains("/api/v1/changes", host.Spans.Text, StringComparison.Ordinal);
    }
}
