// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Credentials;

namespace VitalStream.Web.Tests.Credentials;

/// <summary>
/// Write scopes keep the safety tiers: a group grant means its standard types only, a group with none cannot be
/// granted, blocked types never come with any grant, and single standard types need no consent.
/// </summary>
public sealed class CredentialScopeTests
{
    private const string Glucose = "HKQuantityTypeIdentifierBloodGlucose";

    private const string Insulin = "HKQuantityTypeIdentifierInsulinDelivery";

    private const string Steps = "HKQuantityTypeIdentifierStepCount";

    [Theory]
    [InlineData("reproductive")]
    [InlineData("clinical")]
    [InlineData("workouts")]
    public void GroupWithoutStandardTypes_CannotBeGrantedForWriting(string group) =>
        Assert.Null(CredentialScopes.From(Request(writes: [group])));

    [Fact]
    public void GroupWrite_CoversOnlyItsStandardTypes()
    {
        var scopes = CredentialScopes.From(Request(writes: ["vitals"]))!;
        var types = CredentialScopes.WritableTypes(scopes);

        Assert.NotEmpty(types);
        Assert.DoesNotContain(Insulin, types);
        Assert.DoesNotContain(Glucose, types);
        Assert.All(types, t => Assert.False(WriteTiers.IsBlocked(t) || WriteTiers.IsRestricted(t)));
    }

    [Fact]
    public void StandardType_IsGrantedOnItsOwn_WithoutConsent()
    {
        var scopes = CredentialScopes.From(Request(writes: [Steps]));

        Assert.Equal(new[] { "write:" + Steps }, scopes);
        Assert.Equal([Steps], CredentialScopes.WritableTypes(scopes!));
    }

    [Theory]
    [InlineData(Insulin)]
    [InlineData("HKMedicationDoseEventTypeIdentifierMedicationDoseEvent")]
    [InlineData("HKClinicalTypeIdentifierMedicationRecord")]
    public void BlockedTypes_AreNeverGranted_EvenWithConsent(string type)
    {
        Assert.True(WriteTiers.IsBlocked(type));
        Assert.Null(CredentialScopes.From(Request(writes: [type], consent: [type])));
    }

    [Fact]
    public void RestrictedType_NeedsConsentNamingIt()
    {
        Assert.Null(CredentialScopes.From(Request(writes: [Glucose])));
        Assert.Equal(new[] { "write:" + Glucose }, CredentialScopes.From(Request(writes: [Glucose], consent: [Glucose])));
    }

    [Theory]
    [InlineData("HKCategoryTypeIdentifierPregnancyTestResult", true)]
    [InlineData("HKCorrelationTypeIdentifierBloodPressure", true)]
    [InlineData("HKWorkoutTypeIdentifier", false)]
    [InlineData("HKQuantityTypeIdentifierAppleExerciseTime", false)]
    public void TypesTheAllowListCannotWrite_AreNeverGranted(string type, bool restricted)
    {
        Assert.Null(CredentialScopes.From(Request(writes: [type], consent: restricted ? [type] : null)));
        Assert.Empty(CredentialScopes.WritableTypes(["write:" + type]));
    }

    [Fact]
    public void ReproductiveTypes_IncludingSexualActivity_AreRestricted() =>
        Assert.True(WriteTiers.IsRestricted("HKCategoryTypeIdentifierSexualActivity"));

    [Fact]
    public void WritableTypes_IgnoresBlockedTypesInStoredScopes() =>
        Assert.Empty(CredentialScopes.WritableTypes(["write:" + Insulin, "read:vitals"]));

    private static CredentialRequest Request(string[]? writes = null, string[]? consent = null) =>
        new("Synthetic consumer", [], writes, false, consent, null);
}
