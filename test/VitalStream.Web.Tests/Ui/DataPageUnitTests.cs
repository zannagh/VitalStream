// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Ui.Browsing;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Ui;

/// <summary>The units in the data page's type picker. Every payload is made up.</summary>
public sealed class DataPageUnitTests
{
    private const string Canary = "vs-canary-unit";

    [Fact]
    public void ATypeHasTheUnitItsNewestSampleNames_OrNone()
    {
        static DecryptedSample Sample(string? payload) => new(0, 0, payload, false, false, Guid.NewGuid());

        var units = TypeUnits.From(new Dictionary<string, DecryptedSample>
        {
            ["numbered"] = Sample("""{"value":1,"unit":"kg"}"""),
            ["unitless"] = Sample("""{"value":1}"""),
            ["category"] = Sample("""{"kind":"category"}"""),
            ["unreadable"] = Sample(null),
        });

        Assert.Equal([KeyValuePair.Create("numbered", "kg")], units);
    }

    [PostgresFact]
    public async Task ThePicker_ShowsEachTypesNewestUnit_AsText_AndNeverLogsIt()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, SyntheticBatch.StepType, i => i == 2 ? Canary : "vs-older-unit");
        await UploadAsync(host, userId, phone, "HKQuantityTypeIdentifierDistanceCycling", _ => "<b>m</b>");

        var page = await browser.OpenAsync("/data");
        var from = page.Html.IndexOf("data-picker", StringComparison.Ordinal);
        var picker = page.Html[from..page.Html.IndexOf("</form>", from, StringComparison.Ordinal)];

        Assert.Contains($"Stored unit: <bdi>{Canary}</bdi>", picker, StringComparison.Ordinal);
        Assert.Contains("Stored unit: <bdi>&lt;b&gt;m&lt;/b&gt;</bdi>", picker, StringComparison.Ordinal);
        Assert.DoesNotContain("vs-older-unit", picker, StringComparison.Ordinal);
        Assert.DoesNotContain(Canary, host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task APercentTypeStoredAsCount_SaysItIsAFraction_RightAfterItsUnit_AndAPlainCountDoesNot()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, SyntheticBatch.StepType, _ => "count");
        await UploadAsync(host, userId, phone, "HKQuantityTypeIdentifierBodyFatPercentage", _ => "count", "body");

        var page = await browser.OpenAsync("/data");

        Assert.Contains(
            "<span class=\"meta\">Stored unit: <bdi>count</bdi> (a fraction: 1 = 100 %)</span>",
            PickerType(page.Html, "HKQuantityTypeIdentifierBodyFatPercentage"),
            StringComparison.Ordinal);
        Assert.Contains("Stored unit: <bdi>count</bdi> </span>", PickerType(page.Html, SyntheticBatch.StepType), StringComparison.Ordinal);
        Assert.DoesNotContain("fraction", PickerType(page.Html, SyntheticBatch.StepType), StringComparison.Ordinal);
    }

    // The picker's label of one type.
    private static string PickerType(string html, string type)
    {
        var from = html.IndexOf($"value=\"{type}\"", html.IndexOf("data-picker", StringComparison.Ordinal), StringComparison.Ordinal);
        return html[from..html.IndexOf("</label>", from, StringComparison.Ordinal)];
    }

    private static async Task UploadAsync(
        IdentityHost host,
        Guid userId,
        SyntheticPhone phone,
        string type,
        Func<int, string> unit,
        string group = "activity")
    {
        var uuids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var (batch, dataKey) = await SyntheticBatch.SealAsync(
            host, userId, uuids, group: group, type: type, payload: i => $$"""{"value":{{i}},"unit":"{{unit(i)}}"}""");
        using var owned = dataKey;
        await Devices.UploadTests.UploadAsync(phone, batch);
    }
}
