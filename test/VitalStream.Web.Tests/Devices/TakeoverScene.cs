// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.RecoveryFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// An account whose keys may move from its old phone to a new one now: the old phone handed them over, or the new phone's
/// recovery waited its day. <see cref="TakeOverAsync"/> does it, with a fault if asked.
/// </summary>
internal sealed class TakeoverScene : IAsyncDisposable
{
    public const string WritesPath = "/sync/v1/writes";
    public const string ChangePath = "/sync/v1/handoff/change";

    private readonly bool handoff;
    private readonly byte[] signed;
    private readonly PhoneManifestPin pinBefore;

    private TakeoverScene(TakeoverFaults faults, IdentityHost host, MovedWithClients moved, SyntheticPhone phone, bool handoff, object body, PhoneManifestPin pinBefore)
    {
        (Faults, this.handoff, Host, Moved, New, Body) = (faults, handoff, host, moved, phone, body);
        signed = ManifestOf(body);
        this.pinBefore = pinBefore;
        Next = PhoneManifestVerifier.ReadUnchecked(signed).Manifest;
    }

    public TakeoverFaults Faults { get; }

    public IdentityHost Host { get; }

    public MovedWithClients Moved { get; }

    public SyntheticPhone New { get; }

    /// <summary>Gets the request that takes the keys over: the handoff's change 3, or the recovery's change 4.</summary>
    public object Body { get; }

    /// <summary>Gets the manifest that names the new phone.</summary>
    public PhoneManifest Next { get; }

    public DeviceGrants Grants => Host.Factory.Services.GetRequiredService<DeviceGrants>();

    public static async Task<TakeoverScene> StartAsync(bool handoff)
    {
        var faults = new TakeoverFaults();
        var host = faults.StartHost();
        var moved = await MovedWithClientsAsync(host);
        var phone = await AddRecoveryDeviceAsync(host, moved);
        if (!handoff)
        {
            var change4 = Change4(host, moved, phone.DeviceId, moved.Change2.RecoveryCode);
            Assert.Equal(HttpStatusCode.OK, (await phone.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);
            host.Clock.Advance(PhoneRecoveries.Wait + TimeSpan.FromMinutes(1));
            return new TakeoverScene(faults, host, moved, phone, handoff, change4, await PinAsync(host, moved));
        }

        var change = Rotation(host, moved, moved.Change2.Manifest.Counter + 1, moved.Change2.Signed, to: phone.DeviceId);
        var uploadKey = PhoneManifestVerifier.ReadUnchecked(change).Manifest.Phones[0].UploadPublicKey;
        var handoffId = Guid.NewGuid();
        var sent = PhoneHandoffTests.Handoff(host, moved, handoffId, phone.DeviceId, uploadKey);
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Post, "/sync/v1/handoff", body: sent)).StatusCode);
        return new TakeoverScene(faults, host, moved, phone, handoff, PhoneHandoffTests.Body(moved, change, handoffId), await PinAsync(host, moved));
    }

    /// <summary>The takeover; its exception, or null when it was carried out.</summary>
    public async Task<Exception?> TakeOverAsync(CommitFault fault = CommitFault.None, int cancelAtCommand = 0)
    {
        await using var scope = Host.Factory.Services.CreateAsyncScope();
        return await Faults.RunAsync(fault, cancelAtCommand, async token =>
        {
            if (handoff)
            {
                var request = JsonSerializer.SerializeToElement(Body, JsonSerializerOptions.Web).Deserialize<HandoffChangeRequest>(JsonSerializerOptions.Web);
                var result = await scope.ServiceProvider.GetRequiredService<PhoneSuccessors>().TakeOverAsync(Moved.UserId, New.DeviceId, request, token);
                Assert.Equal(PhoneIntakeOutcome.Accepted, result.Outcome);
                return;
            }

            Assert.True(await scope.ServiceProvider.GetRequiredService<RecoveryCarryOut>().RunAsync(Moved.UserId, token));
        });
    }

    /// <summary>The server stops right after the takeover's commit, before the grant file.</summary>
    public async Task StopAfterCommitAsync()
    {
        Assert.NotNull(await TakeOverAsync(CommitFault.Crash));
        await using var context = Host.Contexts.For(Moved.UserId);
        Assert.Equal(Next.Counter, await context.PhoneManifests.MaxAsync(m => m.Counter));
        Assert.True(Grants.IsRecovery(New.DeviceId, Moved.UserId));
    }

    /// <summary>The owner removes the recovery device on the web; how many went.</summary>
    public async Task<int?> RemoveOnTheWebAsync()
    {
        await using var scope = Host.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PhoneRecoveryControls>().RemoveRecoveryDevicesAsync(Moved.UserId, CancellationToken.None);
    }

    /// <summary>A database writer puts the takeover's manifest, pin and devices into the database themselves.</summary>
    public async Task WriteTakeoverIntoTheDatabaseAsync()
    {
        await using var context = Host.Contexts.For(Moved.UserId);
        var user = await context.Users.SingleAsync();
        var now = Host.Clock.GetUtcNow();
        user.PhonePin = NextPin();
        context.PhoneManifests.Add(new PhoneManifestRow
        {
            UserId = Moved.UserId, Counter = Next.Counter, Signed = signed, Hash = SHA256.HashData(signed), ReceivedAt = now,
        });
        await context.SaveChangesAsync();
    }

    /// <summary>The pin the takeover stores, encoded.</summary>
    public byte[] NextPin()
    {
        var (_, pin) = PhoneManifestChain.Apply(Moved.UserId, pinBefore, [signed], new HashSet<string>(), Host.Clock.GetUtcNow());
        return PhoneManifestPinCodec.Encode(pin!);
    }

    /// <summary>A database writer writes the account's pin; the one before.</summary>
    public async Task<byte[]> WritePinAsync(byte[] pin)
    {
        await using var context = Host.Contexts.For(Moved.UserId);
        var before = await context.Users.Select(u => u.PhonePin).SingleAsync();
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.PhonePin, pin));
        return before!;
    }

    /// <summary>A database writer makes the pin unreadable and pairs every device of the account again; the pin before.</summary>
    public async Task<byte[]> CorruptPinAndReviveAsync()
    {
        await using var context = Host.Contexts.For(Moved.UserId);
        await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, (DateTimeOffset?)null));
        return await WritePinAsync(RandomNumberGenerator.GetBytes(40));
    }

    /// <summary>Cancels from the web (null) or a device.</summary>
    public async Task<RecoveryCancelOutcome> CancelAsync(Guid? deviceId)
    {
        await using var scope = Host.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PhoneRecoveryControls>().CancelAsync(Moved.UserId, deviceId, CancellationToken.None);
    }

    public async Task ActAsync(OwnerAct act)
    {
        switch (act)
        {
            case OwnerAct.CancelOnTheWeb:
                await CancelAsync(null);
                break;
            case OwnerAct.CancelOnTheOldPhone:
                await CancelAsync(Moved.Phone.DeviceId);
                break;
            case OwnerAct.RemoveOnTheWeb:
                await RemoveOnTheWebAsync();
                break;
            default:
                await using (var scope = Host.Factory.Services.CreateAsyncScope())
                {
                    Assert.NotNull(await scope.ServiceProvider.GetRequiredService<PhoneKeysFreeze>().FreezeAsync(Moved.UserId, CancellationToken.None));
                }

                break;
        }
    }

    public Task<int> RunWorkerAsync() => Host.Factory.Services.GetRequiredService<RecoveryWorker>().RunOnceAsync(CancellationToken.None);

    /// <summary>The account's devices in the grant file.</summary>
    public IEnumerable<Guid> NamedPhones() =>
        Grants.GrantedBefore(DateTimeOffset.MaxValue).Where(g => g.UserId == Moved.UserId).Select(g => g.DeviceId);

    public async Task AssertOldPhoneWorksOnAsync()
    {
        Assert.Equal(HttpStatusCode.OK, await UploadAsync(Moved.Phone, Moved.Change2.Manifest));
        Assert.Equal(HttpStatusCode.OK, (await Moved.Phone.GetAsync(WritesPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await UploadAsync(New, Next));
        Assert.Equal(HttpStatusCode.Forbidden, (await New.GetAsync(WritesPath)).StatusCode);
        Assert.True(Grants.IsRecovery(New.DeviceId, Moved.UserId));
    }

    public async Task AssertNewPhoneTookOverAsync()
    {
        Assert.Equal(HttpStatusCode.OK, await UploadAsync(New, Next));
        Assert.Equal(HttpStatusCode.OK, (await New.GetAsync(WritesPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Moved.Phone.GetAsync(WritesPath)).StatusCode);
        Assert.Equal([New.DeviceId], NamedPhones());
        Assert.False(Grants.IsRecovery(New.DeviceId, Moved.UserId));
    }

    public async Task<HttpStatusCode> UploadAsync(SyntheticPhone phone, PhoneManifest manifest)
    {
        var activity = manifest.Groups.Single(g => g.Group == "activity");
        var (batch, dataKey) = SyntheticBatch.SealTo(
            Moved.UserId, (int)manifest.KeyEpoch, "activity", (int)activity.GroupEpoch, activity.PublicKey, [Guid.NewGuid()]);
        using (dataKey)
        {
            using var response = await UploadTests.PostAsync(phone, batch);
            return response.StatusCode;
        }
    }

    public ValueTask DisposeAsync() => Host.DisposeAsync();

    private static async Task<PhoneManifestPin> PinAsync(IdentityHost host, MovedWithClients moved)
    {
        await using var context = host.Contexts.For(moved.UserId);
        return PhoneManifestPinCodec.Decode((await context.Users.Select(u => u.PhonePin).SingleAsync())!);
    }

    private static byte[] ManifestOf(object body) =>
        JsonSerializer.SerializeToElement(body, JsonSerializerOptions.Web).GetProperty("manifest").GetBytesFromBase64();
}
