// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VitalStream.Authentication.Browsing;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Tests;
using VitalStream.Web.Series;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Series.SeriesCalls;

namespace VitalStream.Web.Tests.Series;

/// <summary>The bounds of a series read. A read that stops early says so. Every payload is made up.</summary>
[Trait("Db", "Postgres")]
public sealed class SeriesLimitTests
{
    private static readonly SampleRangeLimits Small = new() { ChunkRows = 2 };

    [PostgresTheory]
    [InlineData(5, "rows")]
    [InlineData(7, null)]
    public async Task TheRowLimit_KeepsTheNewest_AndIsNamedOnlyWhenSomethingIsLeftOut(int maxRows, string? limit)
    {
        var view = await ReadSevenAsync(Small with { MaxRows = maxRows });

        Assert.Equal(limit, view.GetProperty("limit").GetString());
        Assert.Equal(maxRows, view.Starts().Length);
        Assert.Equal(6_000_000, view.Starts()[^1]);
        Assert.Equal(limit is null ? null : 2_000_000L, Covered(view));
    }

    [PostgresFact]
    public async Task TheByteLimitAndTheReadingTime_StopTheRead_AndSaySo()
    {
        var bytes = await ReadSevenAsync(Small with { MaxTotalCiphertextBytes = 1 });
        var time = await ReadSevenAsync(Small with { ReadTime = TimeSpan.Zero });

        Assert.Equal("bytes", bytes.GetProperty("limit").GetString());
        Assert.Equal(0, bytes.GetProperty("rows").GetInt32());
        Assert.Equal("time", time.GetProperty("limit").GetString());
        Assert.Equal(2, time.Starts().Length);
        Assert.Equal(5_000_000, Covered(time));
    }

    [PostgresFact]
    public async Task SamplesOfOneTime_AreAllReadAcrossChunks()
    {
        await using var host = Start(Small);
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, 5, Number, span: (10, 20));
        await browser.UseTokenAsync();

        var view = await browser.SeriesJsonAsync();

        Assert.Equal(5, view.Starts().Length);
        Assert.Equal(5, view.GetProperty("points").EnumerateArray().Select(p => p.GetProperty("value").GetDouble()).Distinct().Count());
    }

    [PostgresFact]
    public async Task PastTheDeadline_TheServerSaysUnavailable()
    {
        await using var host = IdentityHost.Start(services => services
            .Replace(ServiceDescriptor.Singleton(Small with { Deadline = TimeSpan.Zero }))
            .ConfigureDbContext<VitalStreamDbContext>(options => options.AddInterceptors(new HeldSnapshots())));
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, 3, Number);
        await browser.UseTokenAsync();

        using var response = await browser.SeriesAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [PostgresFact]
    public async Task ACancelledRead_Stops()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, 3, Number);
        await using var scope = host.Factory.Services.CreateAsyncScope();
        var reader = scope.ServiceProvider.GetRequiredService<SampleRangeReader>();
        var session = Assert.Single(scope.ServiceProvider.GetRequiredService<KeyVault>().Sessions());
        using var cancelled = new CancellationTokenSource();
        var opened = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(
            userId,
            session,
            new SampleQuery(Devices.SyntheticBatch.StepType),
            () => new object(),
            (_, _) =>
            {
                opened++;
                cancelled.Cancel();
            },
            cancelled.Token));

        Assert.Equal(1, opened);
    }

    [PostgresFact]
    public async Task ABusyAccount_OrServer_IsToldSo()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await PairedAsync(host);
        await browser.UseTokenAsync();
        var gate = host.Factory.Services.GetRequiredService<SeriesGate>();

        for (var slot = 0; slot < SeriesGate.PerAccount; slot++)
        {
            gate.TryEnter(userId);
        }

        using var account = await browser.SeriesAsync();
        gate.Leave(userId);
        for (var slot = SeriesGate.PerAccount - 1; slot < SeriesGate.Total; slot++)
        {
            gate.TryEnter(Guid.NewGuid());
        }

        using var server = await browser.SeriesAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, account.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, server.StatusCode);
    }

    internal static IdentityHost Start(SampleRangeLimits limits) =>
        IdentityHost.Start(services => services.Replace(ServiceDescriptor.Singleton(limits)));

    private static long? Covered(JsonElement view) =>
        view.GetProperty("coveredFromUs") is { ValueKind: JsonValueKind.Number } covered ? covered.GetInt64() : null;

    private static async Task<JsonElement> ReadSevenAsync(SampleRangeLimits limits)
    {
        await using var host = Start(limits);
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, 7, Number);
        await browser.UseTokenAsync();
        return await browser.SeriesJsonAsync();
    }
}
