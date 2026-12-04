// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Entities;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Web.Tests.Writes;

/// <summary>The allow-list, units, ranges and times a write must meet before it is queued.</summary>
public sealed class WriteRulesTests
{
    private const string BodyMass = "HKQuantityTypeIdentifierBodyMass";

    private const string Sleep = "HKCategoryTypeIdentifierSleepAnalysis";

    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);

    private static readonly long NowUs = Now.ToUnixTimeMilliseconds() * 1000;

    [Fact]
    public void AllowList_HoldsNoBlockedOrUnknownType_AndItsTiersMatchTheServers()
    {
        Assert.NotEmpty(WritableTypes.All);
        Assert.All(WritableTypes.All, type =>
        {
            Assert.False(WriteTiers.IsBlocked(type));
            Assert.True(Vs1TypeGroups.TryGetGroup(type, out _));
        });
        Assert.DoesNotContain("HKQuantityTypeIdentifierInsulinDelivery", WritableTypes.All);
        Assert.DoesNotContain("HKQuantityTypeIdentifierAppleExerciseTime", WritableTypes.All);
        Assert.Equal(WriteTier.Restricted, WriteRules.TierOf("HKQuantityTypeIdentifierBloodGlucose"));
        Assert.Equal(WriteTier.Restricted, WriteRules.TierOf("HKCategoryTypeIdentifierMenstrualFlow"));
        Assert.Equal(WriteTier.Standard, WriteRules.TierOf(BodyMass));
    }

    [Theory]
    [InlineData("HKCategoryTypeIdentifierHeadache")]
    [InlineData("HKCategoryTypeIdentifierSkippedHeartbeat")]
    [InlineData("HKCategoryTypeIdentifierSleepChanges")]
    public void SymptomTypes_AreRestricted_AndNotWritable(string type)
    {
        Assert.True(WriteTiers.IsRestricted(type));
        Assert.False(WriteTiers.IsStandard(type));
        Assert.False(WriteTiers.IsBlocked(type));
        Assert.DoesNotContain(type, WritableTypes.All);
    }

    [Fact]
    public void RouteTypes_AreBlocked_SoNoCredentialCanBeGrantedThem()
    {
        Assert.True(WriteTiers.IsBlocked("HKWorkoutRouteTypeIdentifier"));
        Assert.False(WriteTiers.IsStandard("HKWorkoutRouteTypeIdentifier"));
        Assert.Empty(WriteTiers.StandardTypes("routes"));
        Assert.Empty(WriteTiers.StandardTypes("symptoms"));
    }

    [Theory]
    [InlineData("HKQuantityTypeIdentifierRowingSpeed")]
    [InlineData("HKCategoryTypeIdentifierSleepApneaEvent")]
    [InlineData("HKCategoryTypeIdentifierHandwashingEvent")]
    public void NewReadOnlyTypes_AreNotWritable(string type) => Assert.DoesNotContain(type, WritableTypes.All);

    [Fact]
    public void EveryGroupScope_ExpandsToStandardTypesOnly()
    {
        foreach (var group in Vs1TypeGroups.Groups)
        {
            var types = CredentialScopes.WritableTypes([CredentialScopes.WritePrefix + group]);
            Assert.All(types, type =>
            {
                Assert.True(WriteTiers.IsStandard(type));
                Assert.True(WritableTypes.TryGet(type, out _));
            });
            Assert.Equal(WriteTiers.StandardTypes(group).Where(t => WritableTypes.TryGet(t, out _)), types);
        }
    }

    [Theory]
    [InlineData(70.0, "kg", true)]
    [InlineData(1.0, "kg", true)]
    [InlineData(700.0, "kg", true)]
    [InlineData(0.5, "kg", false)]
    [InlineData(701.0, "kg", false)]
    [InlineData(70.0, "lb", false)]
    [InlineData(70.0, null, false)]
    [InlineData(double.NaN, "kg", false)]
    [InlineData(double.PositiveInfinity, "kg", false)]
    public void Quantity_NeedsItsUnitAndRange(double value, string? unit, bool valid) =>
        Assert.Equal(valid, WriteRules.IsValid(new WriteRequest("k", BodyMass, NowUs, NowUs, value, unit), Now));

    [Theory]
    [InlineData(0.0, null, true)]
    [InlineData(5.0, null, true)]
    [InlineData(6.0, null, false)]
    [InlineData(1.5, null, false)]
    [InlineData(1.0, "count", false)]
    public void Category_TakesOnlyListedRawValues(double value, string? unit, bool valid) =>
        Assert.Equal(valid, WriteRules.IsValid(new WriteRequest("k", Sleep, NowUs - 3_600_000_000, NowUs, value, unit), Now));

    [Theory]
    [InlineData("HKCategoryTypeIdentifierMenstrualFlow", true, true)]
    [InlineData("HKCategoryTypeIdentifierMenstrualFlow", false, true)]
    [InlineData("HKCategoryTypeIdentifierMenstrualFlow", null, false)]
    [InlineData("HKCategoryTypeIdentifierSleepAnalysis", null, true)]
    [InlineData("HKCategoryTypeIdentifierSleepAnalysis", true, false)]
    [InlineData("HKCategoryTypeIdentifierSleepAnalysis", false, false)]
    public void CycleStart_IsRequiredForMenstrualFlow_AndRefusedForEveryOtherType(string type, bool? cycleStart, bool valid) =>
        Assert.Equal(valid, WriteRules.IsValid(new WriteRequest("k", type, NowUs, NowUs, 2, null, cycleStart), Now));

    [Theory]
    [InlineData(1.0, true, true)]
    [InlineData(5.0, false, true)]
    [InlineData(5.0, true, false)]
    public void NoFlow_CannotStartACycle(double value, bool cycleStart, bool valid) =>
        Assert.Equal(valid, WriteRules.IsValid(new WriteRequest("k", "HKCategoryTypeIdentifierMenstrualFlow", NowUs, NowUs, value, null, cycleStart), Now));

    [Fact]
    public void Times_StayWithin30DaysBack_ADayAhead_AndTheTypesLongestSpan()
    {
        const long Day = 86_400_000_000;
        bool Valid(string type, long start, long end, double value, string? unit) =>
            WriteRules.IsValid(new WriteRequest("k", type, start, end, value, unit), Now);

        Assert.True(Valid(BodyMass, NowUs - (30 * Day), NowUs - (30 * Day), 70, "kg"));
        Assert.False(Valid(BodyMass, NowUs - (30 * Day) - 1, NowUs - (30 * Day) - 1, 70, "kg"));
        Assert.True(Valid(BodyMass, NowUs + Day, NowUs + Day, 70, "kg"));
        Assert.False(Valid(BodyMass, NowUs + Day + 1, NowUs + Day + 1, 70, "kg"));
        Assert.False(Valid(BodyMass, NowUs, NowUs + 1, 70, "kg"));
        Assert.True(Valid(Sleep, NowUs - Day, NowUs, 1, null));
        Assert.False(Valid(Sleep, NowUs - Day - 1, NowUs, 1, null));
        Assert.False(Valid(Sleep, NowUs, NowUs - 1, 1, null));
    }

    [Theory]
    [InlineData("HKQuantityTypeIdentifierInsulinDelivery")]
    [InlineData("HKMedicationDoseEventTypeIdentifierMedicationDoseEvent")]
    [InlineData("HKQuantityTypeIdentifierAppleStandTime")]
    [InlineData("HKCorrelationTypeIdentifierBloodPressure")]
    [InlineData("NotAType")]
    public void BlockedReadOnlyAndUnknownTypes_AreNeverValid(string type) =>
        Assert.False(WriteRules.IsValid(new WriteRequest("k", type, NowUs, NowUs, 1, "count"), Now));

    [Theory]
    [InlineData("a", true)]
    [InlineData("order-17_v2.retry:1", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("has space", false)]
    [InlineData("ümlaut", false)]
    public void IdempotencyKey_IsShortPlainText(string? key, bool valid) => Assert.Equal(valid, WritePolicy.IsIdempotencyKey(key));

    [Fact]
    public void IdempotencyKey_IsAtMost64Characters()
    {
        Assert.True(WritePolicy.IsIdempotencyKey(new string('a', 64)));
        Assert.False(WritePolicy.IsIdempotencyKey(new string('a', 65)));
    }
}
