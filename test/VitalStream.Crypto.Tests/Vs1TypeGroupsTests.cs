// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.Tests;

public sealed class Vs1TypeGroupsTests
{
    [Fact]
    public void Groups_AreTheDesignGroupsAndTheSymptomsRoutesLocationAndDeviceGroups()
    {
        string[] expected = ["activity", "body", "vitals", "sleep", "nutrition", "mindfulness", "reproductive", "symptoms", "workouts", "routes", "location", "device", "clinical"];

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
    [InlineData("HKWorkoutRouteTypeIdentifier", "routes")]
    [InlineData("VitalStreamContextLocation", "location")]
    [InlineData("VitalStreamContextVisit", "location")]
    [InlineData("VitalStreamContextTrack", "location")]
    [InlineData("VitalStreamContextWorkout", "location")]
    [InlineData("VitalStreamContextWifi", "device")]
    [InlineData("VitalStreamContextCharging", "device")]
    [InlineData("HKCategoryTypeIdentifierAudioExposureEvent", "vitals")]
    public void KnownTypes_MapToTheirGroup(string type, string group)
    {
        Assert.True(Vs1TypeGroups.TryGetGroup(type, out var actual));
        Assert.Equal(group, actual);
    }

    private static readonly string[] Symptoms =
    [
        "AbdominalCramps", "Acne", "AppetiteChanges", "BladderIncontinence", "Bloating", "BreastPain",
        "ChestTightnessOrPain", "Chills", "Constipation", "Coughing", "Diarrhea", "Dizziness", "DrySkin", "Fainting",
        "Fatigue", "Fever", "GeneralizedBodyAche", "HairLoss", "Headache", "Heartburn", "HotFlashes", "LossOfSmell",
        "LossOfTaste", "LowerBackPain", "MemoryLapse", "MoodChanges", "Nausea", "NightSweats", "PelvicPain",
        "RapidPoundingOrFlutteringHeartbeat", "RunnyNose", "ShortnessOfBreath", "SinusCongestion", "SkippedHeartbeat",
        "SleepChanges", "SoreThroat", "VaginalDryness", "Vomiting", "Wheezing",
    ];

    [Theory]
    [InlineData("HKQuantityTypeIdentifierCrossCountrySkiingSpeed", "activity")]
    [InlineData("HKQuantityTypeIdentifierPaddleSportsSpeed", "activity")]
    [InlineData("HKQuantityTypeIdentifierRowingSpeed", "activity")]
    [InlineData("HKQuantityTypeIdentifierWorkoutEffortScore", "activity")]
    [InlineData("HKQuantityTypeIdentifierEstimatedWorkoutEffortScore", "activity")]
    [InlineData("HKCategoryTypeIdentifierHandwashingEvent", "activity")]
    [InlineData("HKCategoryTypeIdentifierToothbrushingEvent", "activity")]
    [InlineData("HKCategoryTypeIdentifierSleepApneaEvent", "sleep")]
    public void NewQuantityAndEventTypes_MapToTheirGroup(string type, string group)
    {
        Assert.True(Vs1TypeGroups.TryGetGroup(type, out var actual));
        Assert.Equal(group, actual);
    }

    [Fact]
    public void SymptomTypes_AreInTheirOwnGroup()
    {
        Assert.Equal(39, Symptoms.Length);
        Assert.All(Symptoms, name =>
        {
            Assert.True(Vs1TypeGroups.TryGetGroup("HKCategoryTypeIdentifier" + name, out var group), name);
            Assert.Equal("symptoms", group);
        });
    }

    /// <summary>Names HealthKit does not use: the route type's string and the environmental audio event's differ.</summary>
    [Theory]
    [InlineData("HKWorkoutRoute")]
    [InlineData("HKCategoryTypeIdentifierEnvironmentalAudioExposureEvent")]
    public void NamesHealthKitDoesNotUse_HaveNoGroup(string type) => Assert.False(Vs1TypeGroups.TryGetGroup(type, out _));

    [Fact]
    public void UnknownTypes_HaveNoGroup()
    {
        Assert.False(Vs1TypeGroups.TryGetGroup("SyntheticUnknownType", out _));
        Assert.False(Vs1TypeGroups.TryGetGroup("hkquantitytypeidentifierheartrate", out _));
    }
}
