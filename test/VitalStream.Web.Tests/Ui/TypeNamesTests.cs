// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;
using VitalStream.Crypto.TypeGroups;
using VitalStream.Web.Ui.Browsing;

namespace VitalStream.Web.Tests.Ui;

public sealed class TypeNamesTests
{
    [Theory]
    [InlineData("HKQuantityTypeIdentifierStepCount", "Steps")]
    [InlineData("HKQuantityTypeIdentifierHeartRate", "Heart rate")]
    [InlineData("HKQuantityTypeIdentifierHeartRateVariabilitySDNN", "Heart rate variability (SDNN)")]
    [InlineData("HKQuantityTypeIdentifierDietaryVitaminB12", "Vitamin B12")]
    [InlineData("HKCategoryTypeIdentifierSleepAnalysis", "Sleep")]
    [InlineData("HKWorkoutTypeIdentifier", "Workouts")]
    [InlineData("VitalStreamContextWifi", "Wi-Fi")]
    [InlineData("HKQuantityTypeIdentifier", "HKQuantityTypeIdentifier")]
    [InlineData("SomethingElse", "SomethingElse")]
    public void ATypeHasAReadableName(string type, string name) => Assert.Equal(name, TypeNames.For(type));

    [Fact]
    public void EveryListedType_HasItsOwnReadableNameWithinItsGroup()
    {
        Assert.All(Vs1TypeGroups.GroupByType.Keys, type => Assert.DoesNotContain("Identifier", TypeNames.For(type), StringComparison.Ordinal));
        Assert.All(
            Vs1TypeGroups.GroupByType.Keys.GroupBy(t => TypeNames.GroupOf(t) + "/" + TypeNames.For(t)),
            same => Assert.Single(same));
    }

    [Theory]
    [InlineData("HKQuantityTypeIdentifierHeartRate", "Vitals")]
    [InlineData("SomethingElse", "Other")]
    public void ATypeIsListedUnderItsGroup(string type, string group) => Assert.Equal(group, TypeNames.GroupOf(type));

    [Fact]
    public void TheFirstTypeToShow_IsACommonOne_ElseTheLastUploaded()
    {
        static SampleTypeSummary Type(string name, int day) => new(name, 1, 0, 0, DateTimeOffset.UnixEpoch.AddDays(day));

        Assert.Equal(
            "HKQuantityTypeIdentifierStepCount",
            TypeNames.FirstToShow([Type("A", 9), Type("HKQuantityTypeIdentifierStepCount", 1)]));
        Assert.Equal("B", TypeNames.FirstToShow([Type("A", 1), Type("B", 2)]));
    }

    [Theory]
    [InlineData(-5, "just now")]
    [InlineData(61, "1 minute ago")]
    [InlineData(7200, "2 hours ago")]
    [InlineData(259200, "3 days ago")]
    public void AnAgeIsSaidInItsLargestUnit(int seconds, string text) => Assert.Equal(text, TypeNames.Ago(TimeSpan.FromSeconds(seconds)));
}
