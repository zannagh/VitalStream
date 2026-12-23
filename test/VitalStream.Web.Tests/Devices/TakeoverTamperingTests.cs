// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Core.Tests;
using static VitalStream.Web.Tests.Devices.TakeoverScene;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// A database writer around a takeover: the owner's cancel and removal on the web work whatever pin he writes, the old phone
/// gets nothing while the pin is unreadable after a commit, and a proposal that never took effect is gone once the owner or
/// the old phone acts, but never one that did.
/// </summary>
public sealed partial class TakeoverTamperingTests
{
    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheOwnersCancel_WorksUnderAForgedOrMalformedPin(bool malformed)
    {
        await using var scene = await StartAsync(handoff: false);
        var restore = await HideRecoveryAsync(scene, malformed);
        Assert.Equal(RecoveryCancelOutcome.Cancelled, await scene.CancelAsync(null));

        await restore();
        await scene.RunWorkerAsync();
        await scene.AssertOldPhoneWorksOnAsync();
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheOwnersRemoval_WorksUnderAForgedOrMalformedPin(bool malformed)
    {
        await using var scene = await StartAsync(handoff: false);
        var restore = await HideRecoveryAsync(scene, malformed);
        Assert.Equal(1, await scene.RemoveOnTheWebAsync());

        await restore();
        await scene.RunWorkerAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await scene.New.GetAsync(WritesPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await scene.UploadAsync(scene.Moved.Phone, scene.Moved.Change2.Manifest));
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePinCorruptedRightAfterTheCommit_StillEndsInTheNewPhoneAlone(bool handoff)
    {
        await using var scene = await StartAsync(handoff);
        byte[]? pin = null;
        scene.Faults.Committed = async () => pin = await scene.CorruptPinAndReviveAsync();
        Assert.Null(await scene.TakeOverAsync());

        Assert.NotNull(pin);
        Assert.Equal([scene.New.DeviceId], scene.NamedPhones());
        Assert.Equal(HttpStatusCode.Unauthorized, (await scene.Moved.Phone.GetAsync(WritesPath)).StatusCode);
        await scene.WritePinAsync(pin);
        await scene.AssertNewPhoneTookOverAsync();
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StoppedAfterTheCommit_WithTheCorruptedPin_TheOldPhoneGetsNothing_AndKeepsItsKeys(bool handoff)
    {
        await using var scene = await StartAsync(handoff);
        await scene.StopAfterCommitAsync();
        var pin = await scene.CorruptPinAndReviveAsync();

        // 503, not 401: whether the commit took effect is not known here, and a phone told it is unpaired deletes its keys.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await scene.Moved.Phone.GetAsync(WritesPath)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await scene.UploadAsync(scene.Moved.Phone, scene.Moved.Change2.Manifest));
        Assert.NotEqual(HttpStatusCode.OK, (await scene.New.GetAsync(WritesPath)).StatusCode);

        await scene.WritePinAsync(pin);
        Assert.Equal(HttpStatusCode.Unauthorized, (await scene.Moved.Phone.GetAsync(WritesPath)).StatusCode);
        await scene.AssertNewPhoneTookOverAsync();
    }

    [PostgresTheory]
    [InlineData(OwnerAct.CancelOnTheWeb, true)]
    [InlineData(OwnerAct.CancelOnTheWeb, false)]
    [InlineData(OwnerAct.RemoveOnTheWeb, true)]
    [InlineData(OwnerAct.RemoveOnTheWeb, false)]
    [InlineData(OwnerAct.Freeze, true)]
    [InlineData(OwnerAct.Freeze, false)]
    [InlineData(OwnerAct.CancelOnTheOldPhone, true)]
    [InlineData(OwnerAct.CancelOnTheOldPhone, false)]
    public async Task AProposalThatNeverTookEffect_IsGoneOnceTheOwnerOrTheOldPhoneActs(OwnerAct act, bool handoff)
    {
        await using var scene = await StartAsync(handoff);
        Assert.NotNull(await scene.TakeOverAsync(CommitFault.Unanswered));
        await scene.ActAsync(act);
        await scene.WriteTakeoverIntoTheDatabaseAsync();

        await scene.New.GetAsync(WritesPath);
        await scene.RunWorkerAsync();
        Assert.Contains(scene.Moved.Phone.DeviceId, scene.NamedPhones());
        Assert.NotEqual(HttpStatusCode.OK, (await scene.New.GetAsync(WritesPath)).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, await scene.UploadAsync(scene.New, scene.Next));
    }

    [PostgresTheory]
    [InlineData(OwnerAct.CancelOnTheWeb, true)]
    [InlineData(OwnerAct.CancelOnTheWeb, false)]
    [InlineData(OwnerAct.RemoveOnTheWeb, true)]
    [InlineData(OwnerAct.RemoveOnTheWeb, false)]
    [InlineData(OwnerAct.Freeze, true)]
    [InlineData(OwnerAct.Freeze, false)]
    [InlineData(OwnerAct.CancelOnTheOldPhone, true)]
    [InlineData(OwnerAct.CancelOnTheOldPhone, false)]
    public async Task ACommitThatTookEffect_SurvivesAnActBeforeItsSettlement(OwnerAct act, bool handoff)
    {
        await using var scene = await StartAsync(handoff);
        await scene.StopAfterCommitAsync();
        await scene.ActAsync(act);
        await scene.AssertNewPhoneTookOverAsync();
    }

    [PostgresTheory]
    [InlineData(OwnerAct.CancelOnTheWeb, true)]
    [InlineData(OwnerAct.CancelOnTheWeb, false)]
    [InlineData(OwnerAct.RemoveOnTheWeb, true)]
    [InlineData(OwnerAct.RemoveOnTheWeb, false)]
    [InlineData(OwnerAct.Freeze, true)]
    [InlineData(OwnerAct.Freeze, false)]
    [InlineData(OwnerAct.CancelOnTheOldPhone, true)]
    [InlineData(OwnerAct.CancelOnTheOldPhone, false)]
    public async Task ACommitThatTookEffect_SurvivesAnActBeforeTheAnchorConfirmsIt(OwnerAct act, bool handoff)
    {
        await using var scene = await StartAsync(handoff);
        scene.Faults.Committed = () => scene.ActAsync(act);
        Assert.Null(await scene.TakeOverAsync());
        await scene.AssertNewPhoneTookOverAsync();
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAnchorFileFromBeforeThePhoneWasRecorded_StillLoads_AndSettles(bool handoff)
    {
        await using var scene = await StartAsync(handoff);
        ForgetPhones(scene);
        await scene.AssertOldPhoneWorksOnAsync();

        await scene.StopAfterCommitAsync();
        ForgetPhones(scene);
        await scene.AssertNewPhoneTookOverAsync();
    }

    // Hides the waiting recovery and writes a pin naming its device, or no pin at all; what puts both back.
    private static async Task<Func<Task>> HideRecoveryAsync(TakeoverScene scene, bool malformed)
    {
        await using var context = scene.Host.Contexts.For(scene.Moved.UserId);
        var row = await context.PhoneRecoveries.AsNoTracking().SingleAsync();
        await context.PhoneRecoveries.ExecuteDeleteAsync();
        var pin = await scene.WritePinAsync(malformed ? RandomNumberGenerator.GetBytes(40) : scene.NextPin());
        return async () =>
        {
            await scene.WritePinAsync(pin);
            await using var again = scene.Host.Contexts.For(scene.Moved.UserId);
            again.PhoneRecoveries.Add(row);
            await again.SaveChangesAsync();
        };
    }

    // The anchor file as an earlier server wrote it: no phone beside any manifest, not even an empty field.
    private static void ForgetPhones(TakeoverScene scene)
    {
        File.WriteAllText(scene.Host.AnchorFile, PhoneField().Replace(File.ReadAllText(scene.Host.AnchorFile), string.Empty));
        Assert.DoesNotContain("PhoneId", File.ReadAllText(scene.Host.AnchorFile), StringComparison.Ordinal);
        AnchorFileEntries.Reload(scene.Host.Factory.Services.GetRequiredService<ManifestAnchors>());
    }

    [GeneratedRegex(",\"PhoneId\":(null|\"[^\"]*\")")]
    private static partial Regex PhoneField();
}
