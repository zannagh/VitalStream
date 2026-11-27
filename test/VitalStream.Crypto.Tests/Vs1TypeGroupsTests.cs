// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.Tests;

public sealed class Vs1TypeGroupsTests
{
    [Fact]
    public void Groups_AreTheNineDesignGroups()
    {
        string[] expected = ["activity", "body", "vitals", "sleep", "nutrition", "mindfulness", "reproductive", "workouts", "clinical"];

        Assert.True(Vs1TypeGroups.Groups.SetEquals(expected));
    }

    [Fact]
    public void EveryTypeAndGroup_IsPrintableAscii()
    {
        var identifiers = Vs1TypeGroups.GroupByType.Keys.Concat(Vs1TypeGroups.Groups);

        Assert.All(identifiers, id => Assert.Matches("^[!-~]+$", id));
    }

    [Theory]
    [InlineData("HKQuantityTypeIdentifierHeartRate", "vitals")]
    [InlineData("HKCategoryTypeIdentifierSleepAnalysis", "sleep")]
    [InlineData("HKCategoryTypeIdentifierMenstrualFlow", "reproductive")]
    [InlineData("HKWorkoutTypeIdentifier", "workouts")]
    public void KnownTypes_MapToTheirGroup(string type, string group)
    {
        Assert.True(Vs1TypeGroups.TryGetGroup(type, out var actual));
        Assert.Equal(group, actual);
    }

    [Fact]
    public void UnknownTypes_HaveNoGroup()
    {
        Assert.False(Vs1TypeGroups.TryGetGroup("SyntheticUnknownType", out _));
        Assert.False(Vs1TypeGroups.TryGetGroup("hkquantitytypeidentifierheartrate", out _));
    }
}
