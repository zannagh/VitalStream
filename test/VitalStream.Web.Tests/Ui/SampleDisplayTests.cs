// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Numbers, times and the chart made from whatever a device sent.</summary>
public sealed class SampleDisplayTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1]")]
    [InlineData("""{"value":"12"}""")]
    [InlineData("""{"value":1e999}""")]
    [InlineData("""{"unit":"count"}""")]
    public void APayloadWithoutAFiniteNumber_HasNoValue(string? payload) => Assert.Null(SampleValue.Read(payload));

    [Fact]
    public void AValue_KeepsItsUnit_UnlessItIsNotOne()
    {
        Assert.Equal("61.5 count/min", SampleValue.Read("""{"value":61.5,"unit":"count/min"}""")!.Text);
        Assert.Equal("2", SampleValue.Read("""{"value":2,"unit":7}""")!.Text);
        Assert.Equal("2", SampleValue.Read($$"""{"value":2,"unit":"{{new string('u', 33)}}"}""")!.Text);
    }

    private const string Systolic = "HKQuantityTypeIdentifierBloodPressureSystolic";

    private const string Diastolic = "HKQuantityTypeIdentifierBloodPressureDiastolic";

    [Fact]
    public void ABloodPressureCorrelation_ShowsSystolicOverDiastolic_InAnyMemberOrder()
    {
        var payload = $$"""{"kind":"correlation","members":[{"type":"{{Diastolic}}","value":80,"unit":"mmHg"},{"type":"{{Systolic}}","value":120,"unit":"mmHg"}]}""";

        Assert.Equal("120/80 mmHg", CorrelationSummary.Read(payload));
    }

    [Fact]
    public void AFoodCorrelation_ShowsHowManyMembersItHolds_OmittedOnesIncluded()
    {
        var payload = """{"kind":"correlation","members":[{"type":"HKQuantityTypeIdentifierDietaryProtein","value":3,"unit":"g"},{"type":"HKQuantityTypeIdentifierDietarySugar","value":1,"unit":"g"}],"membersOmitted":5}""";

        Assert.Equal("7 members", CorrelationSummary.Read(payload));
        Assert.Equal("1 member", CorrelationSummary.Read("""{"kind":"correlation","members":[{"type":"x"}]}"""));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("""{"kind":"quantity","value":1}""")]
    [InlineData("""{"kind":"correlation"}""")]
    [InlineData("""{"kind":"correlation","members":"x"}""")]
    [InlineData("""{"kind":"correlation","members":[]}""")]
    public void ApayloadThatIsNotACorrelationWithMembers_HasNoSummary(string? payload) => Assert.Null(CorrelationSummary.Read(payload));

    [Fact]
    public void BloodPressureWithAMissingOrBadReading_FallsBackToTheMemberCount_AndNeverEchoesText()
    {
        var odd = $$"""{"kind":"correlation","members":[{"type":"{{Systolic}}","value":"<b>x</b>","unit":"mmHg"},{"type":"{{Diastolic}}","value":80}]}""";
        var summary = CorrelationSummary.Read(odd);

        Assert.Equal("2 members", summary);
        var longUnit = $$"""{"kind":"correlation","members":[{"type":"{{Systolic}}","value":120,"unit":"{{new string('u', 33)}}"},{"type":"{{Diastolic}}","value":80}]}""";
        Assert.Equal("120/80", CorrelationSummary.Read(longUnit));
    }

    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(long.MaxValue)]
    public void AnyTime_Renders(long microseconds) => Assert.NotEmpty(SampleTime.Text(microseconds));

    [Theory]
    [InlineData("1970-01-02", "1970-01-01")]
    [InlineData("yesterday", null)]
    [InlineData(null, "1970-13-01")]
    public void ABadRange_IsRefused(string? first, string? last) => Assert.False(SampleTime.TryRange(first, last, out _, out _));

    [Fact]
    public void ARange_IncludesBothDays()
    {
        Assert.True(SampleTime.TryRange("1970-01-01", "1970-01-02", out var from, out var before));
        Assert.Equal((0L, 172_800_000_000L), (from, before));
        Assert.True(SampleTime.TryRange(null, "9999-12-31", out from, out before));
        Assert.Equal((long.MinValue, long.MaxValue), (from, before));
    }

    [Fact]
    public void TheChart_HoldsOnlyPathNumbers_AndRefusesWhatItCannotScale()
    {
        var chart = SampleChart.For([Sample(0, 1), Sample(10, 3)])!;

        Assert.Equal("M6 194L594 6", chart.Line);
        Assert.Equal("M6 194L594 6L594 194L6 194Z", chart.Area);
        Assert.Equal([(6.0, 194.0), (594.0, 6.0)], chart.Dots.Select(d => (d.X, d.Y)));
        Assert.Equal(2, chart.Middle);
        Assert.NotNull(SampleChart.For([Sample(5, 2), Sample(5, 2)]));
        Assert.NotNull(SampleChart.For([Sample(long.MinValue, 1), Sample(long.MaxValue, 2)]));
        Assert.Null(SampleChart.For([Sample(0, 1)]));
        Assert.Null(SampleChart.For([Sample(0, 1e308), Sample(1, -1e308)]));
        Assert.Null(SampleChart.For([Sample(0, 1), new DecryptedSample(1, 1, """{"value":1,"unit":"m"}""", false)]));
    }

    [Fact]
    public void AnUploadsAge_DecidesTheChip()
    {
        var now = DateTimeOffset.UnixEpoch.AddDays(100);

        Assert.Equal("ok", UploadHealth.For(now.AddHours(-23), now).Style);
        Assert.Equal("warn", UploadHealth.For(now.AddDays(-3), now).Style);
        Assert.Equal("bad", UploadHealth.For(now.AddDays(-8), now).Style);
        Assert.Equal("ok", UploadHealth.For(now.AddMinutes(5), now).Style);
    }

    private static DecryptedSample Sample(long at, double value) =>
        new(at, at, "{\"value\":" + value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "}", false);
}
