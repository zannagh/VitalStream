// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.RegularExpressions;
using VitalStream.Core.Tests;
using VitalStream.Web.Limits;
using VitalStream.Web.Series;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Series.SeriesCalls;

namespace VitalStream.Web.Tests.Series;

/// <summary>Who may read a series, and what a request must look like. Every payload is made up.</summary>
[Trait("Db", "Postgres")]
public sealed class SeriesAccessTests
{
    private const string Canary = "vscanaryserie";

    // The value as a number of its own: not after a dot (a timestamp's fraction of a second, which once held
    // 2718281) nor inside a longer word or number (span ids, ticks, epochs).
    private const string ValueCanary = "314159";
    private static readonly Regex LoggedValue = new($@"(?<![\w.]){ValueCanary}(?!\w)", RegexOptions.CultureInvariant);

    [PostgresFact]
    public async Task WithoutASession_OrOnceLocked_NothingIsRead()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, 3, Number);
        await browser.UseTokenAsync();
        using var stranger = host.NewBrowser();

        using var anonymous = await stranger.SeriesAsync();
        using var locking = await browser.PostAsync("/account/lock");
        using var locked = await browser.SeriesAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        locking.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, locked.StatusCode);
        Assert.Empty(await locked.Content.ReadAsStringAsync());
    }

    [PostgresFact]
    public async Task AMissingOrForeignToken_OrOrigin_IsRefused()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await PairedAsync(host);
        using var other = await IdentityFlows.SignedInAsync(host, userId);
        await other.UseTokenAsync();

        using var without = await browser.SeriesAsync();
        await browser.UseTokenAsync();
        var own = browser.Headers[TokenHeader];
        browser.Headers[TokenHeader] = other.Headers[TokenHeader];
        using var foreign = await browser.SeriesAsync();
        browser.Headers[TokenHeader] = own;
        browser.Origin = "https://sibling.vitalstream.test";
        using var crossOrigin = await browser.SeriesAsync();

        Assert.Equal(HttpStatusCode.BadRequest, without.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, crossOrigin.StatusCode);
    }

    [PostgresFact]
    public async Task AnotherAccount_SeesNoneOfTheSamples()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, 3, Number);
        var (_, other, _) = await PairedAsync(host);
        await other.UseTokenAsync();

        var view = await other.SeriesJsonAsync();

        Assert.Equal(0, view.GetProperty("rows").GetInt32());
        Assert.Empty(view.Starts());
    }

    [PostgresFact]
    public async Task ABadOrOversizedBody_IsRefused()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await PairedAsync(host);
        await browser.UseTokenAsync();
        object[] bad =
        [
            new { },
            new { type = string.Empty },
            new { type = new string('x', SeriesRequest.MaxTypeChars + 1) },
            new { type = "a\0b" },
            new { type = "t", fromUs = 5, beforeUs = 5 },
            new { type = "t", fromUs = "yesterday" },
        ];

        foreach (var body in bad)
        {
            using var refused = await browser.PostAsync(SeriesEndpoints.Path, body);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        using var large = await browser.PostContentAsync(SeriesEndpoints.Path, new StringContent(new string(' ', SeriesEndpoints.MaxBodyBytes + 1)));
        using var get = await browser.GetAsync(SeriesEndpoints.Path);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, large.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, get.StatusCode);
    }

    [PostgresFact]
    public async Task EachCall_IsChargedToTheClientsBudget()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await PairedAsync(host);
        await browser.UseTokenAsync();
        var status = HttpStatusCode.OK;

        for (var call = 0; call <= IdentityLimiters.SeriesRequestsPerMinute && status == HttpStatusCode.OK; call++)
        {
            using var response = await browser.SeriesAsync();
            status = response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, status);
    }

    [PostgresFact]
    public async Task TypeAndValues_StayOutOfTheLogs()
    {
        Assert.Matches(LoggedValue, "value=" + ValueCanary + ".0;");
        Assert.DoesNotMatch(LoggedValue, "20:21:50." + ValueCanary + "1 span a" + ValueCanary + "f");

        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, 2, _ => $$"""{"value":{{ValueCanary}},"unit":"{{Canary}}"}""");
        await browser.UseTokenAsync();

        var view = await browser.SeriesJsonAsync(type: Devices.SyntheticBatch.StepType);
        await browser.SeriesJsonAsync(type: Canary + "type");
        using var broken = await browser.PostAsync(SeriesEndpoints.Path, new { type = Canary, fromUs = Canary });

        Assert.Equal(Canary, view.GetProperty("unit").GetString());
        Assert.DoesNotContain(Canary, host.Logs.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Canary, host.Spans.Text, StringComparison.Ordinal);
        Assert.DoesNotMatch(LoggedValue, host.Logs.Text);
    }
}
