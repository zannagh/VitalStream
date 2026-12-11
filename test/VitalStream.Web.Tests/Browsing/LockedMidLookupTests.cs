// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Browsing;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Ui;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Browsing;

/// <summary>A session that locks while a lookup is running gets nothing of it. All payloads are made up.</summary>
[Trait("Db", "Postgres")]
public sealed class LockedMidLookupTests
{
    private const string Latitude = "0.1234567";

    private const string Unit = "vs-canary-unit";

    [PostgresTheory]
    [InlineData("newest")]
    [InlineData("samples")]
    [InlineData("units")]
    public async Task TheBrowser_AnswersLocked_NotEmptyAndNotWhatItRead(string lookup)
    {
        var interceptor = new LockMidLookup();
        await using var host = IdentityHost.Start(interceptor.Register);
        var (userId, _, phone) = await PairedAsync(host);
        await UploadStepsAsync(host, userId, phone);
        var (vault, session) = Session(host, userId);
        await using var scope = host.Factory.Services.CreateAsyncScope();
        var browser = scope.ServiceProvider.GetRequiredService<SampleBrowser>();
        interceptor.Arm(1, () => vault.Lock(session));

        object? answer = lookup switch
        {
            "newest" => await browser.NewestStartAsync(userId, session, SyntheticBatch.StepType, long.MaxValue, CancellationToken.None),
            "samples" => await browser.ReadAsync(userId, session, new SampleQuery(SyntheticBatch.StepType), CancellationToken.None),
            _ => await browser.NewestOfEachAsync(userId, session, [SyntheticBatch.StepType], CancellationToken.None),
        };

        Assert.True(interceptor.Ran);
        Assert.Null(answer);
    }

    // Reads of the samples while the page opens, in order: the newest start, then the day's three types and its map.
    [PostgresTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public async Task OpeningTheLocationPage_SaysLocked_AndShowsNothingOfTheDay(int read)
    {
        var interceptor = new LockMidLookup();
        await using var host = IdentityHost.Start(interceptor.Register);
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadLocationAsync(host, userId, browser, phone);
        var (vault, session) = Session(host, userId);
        interceptor.Arm(read, () => vault.Lock(session));

        var page = await browser.OpenAsync("/context");

        Assert.True(interceptor.Ran);
        Assert.Contains("This server cannot open your data", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Nothing recorded", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("1970-01-01", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain(Latitude, page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain(Latitude, host.Logs.Text, StringComparison.Ordinal);
    }

    // Reads of the samples while the page opens, in order: the list of types, their units, the first graph.
    [PostgresTheory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task OpeningTheDataPage_SaysLocked_AndListsNoType(int read)
    {
        var interceptor = new LockMidLookup();
        await using var host = IdentityHost.Start(interceptor.Register);
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadStepsAsync(host, userId, phone);
        var (vault, session) = Session(host, userId);
        interceptor.Arm(read, () => vault.Lock(session));

        var page = await browser.OpenAsync("/data");

        Assert.True(interceptor.Ran);
        Assert.Contains("This server cannot open your data", page.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(SyntheticBatch.StepType, page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain(Unit, page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain(Unit, host.Logs.Text, StringComparison.Ordinal);
    }

    // A post without a type reads no samples itself, so only the units' own answer can tell the page of the lock.
    [PostgresFact]
    public async Task APostWithoutAType_LockedDuringTheUnits_SaysLocked_AndListsNoType()
    {
        var interceptor = new LockMidLookup();
        await using var host = IdentityHost.Start(interceptor.Register);
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadStepsAsync(host, userId, phone);
        var (vault, session) = Session(host, userId);
        var token = PageForms.Token((await browser.OpenAsync("/data")).Html);
        interceptor.Arm(2, () => vault.Lock(session));

        using var response = await browser.PostFormAsync(
            "/data",
            [new("Type", string.Empty), new("_handler", "show"), new(PageForms.TokenField, token)]);
        var html = await response.Content.ReadAsStringAsync();

        Assert.True(interceptor.Ran);
        Assert.Contains("This server cannot open your data", html, StringComparison.Ordinal);
        Assert.DoesNotContain(SyntheticBatch.StepType, html, StringComparison.Ordinal);
        Assert.DoesNotContain(Unit, html, StringComparison.Ordinal);
    }

    private static (KeyVault Vault, Guid Session) Session(IdentityHost host, Guid userId)
    {
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        return (vault, Assert.Single(vault.Sessions(), session => vault.IsUnlocked(session, userId)));
    }

    private static async Task UploadStepsAsync(IdentityHost host, Guid userId, SyntheticPhone phone)
    {
        var (batch, dataKey) = await SyntheticBatch.SealAsync(
            host, userId, [Guid.NewGuid()], payload: _ => $$"""{"value":1,"unit":"{{Unit}}"}""");
        using var owned = dataKey;
        await UploadTests.UploadAsync(phone, batch);
    }

    private static async Task UploadLocationAsync(IdentityHost host, Guid userId, Browser browser, SyntheticPhone phone)
    {
        using var enabled = await browser.PostAsync("/account/context/enable");
        enabled.EnsureSuccessStatusCode();
        var (batch, dataKey) = await SyntheticBatch.SealAsync(
            host,
            userId,
            [Guid.NewGuid()],
            group: "location",
            type: "VitalStreamContextLocation",
            payload: _ => $$$"""{"location":{"latitude":{{{Latitude}}},"longitude":-30.5}}""");
        using var owned = dataKey;
        await UploadTests.UploadAsync(phone, batch);
    }
}
