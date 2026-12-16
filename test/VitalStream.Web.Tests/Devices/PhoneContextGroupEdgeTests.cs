// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Devices;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Web.Tests.Api;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.ContextGroupFlows;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.PhoneKeyFlows;
using static VitalStream.Web.Tests.Devices.RecoveryFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The edges of adding context groups: a group a change 0 dropped keeps its history seals, every manifest of a run needs
/// the seals of what it lists, only the pinned phone sends seals, and deleting the stored data on the web is told.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PhoneContextGroupEdgeTests
{
    private const string LocationType = "VitalStreamContextLocation";

    [PostgresFact]
    public async Task AGroupAChange0Dropped_KeepsItsSealsForARecovery_AndComesBackOnlyWithTheKeyItHadAtThatEpoch()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var recovery = await AddRecoveryDeviceAsync(host, moved);
        var on = await TurnOnAsync(host, moved);
        var location = on.Change2.Manifest.Groups.Single(g => g.Group == "location");
        var (dropped, _) = Listing(host, on, on.Change2.Manifest.Counter + 1, on.Change2.Signed, on.Change2.Manifest.Groups.Where(g => g.Group != "location"));
        Assert.Equal(HttpStatusCode.OK, (await PostManifestAsync(on, dropped)).StatusCode);

        Assert.Contains(await SealsAsync(recovery), s => s.Target == "location" && s.GroupEpoch == 1 && s.PublicKey.SequenceEqual(location.PublicKey));

        // At the epoch it was dropped at, only the key it had there fits; a newer key's seal is not served until listed.
        await AssertRefusedAsync(await SendSealsAsync(on.Phone, Seal("location", 1, PublicOf(NewX25519Private()))), "listed");
        Assert.Equal(HttpStatusCode.NoContent, (await SendSealsAsync(on.Phone, Seal("location", 1, location.PublicKey))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendSealsAsync(on.Phone, Seal("location", 2, PublicOf(NewX25519Private())))).StatusCode);
        var served = await SealsAsync(recovery);
        Assert.Contains(served, s => s.Target == "location" && s.GroupEpoch == 1);
        Assert.DoesNotContain(served, s => s.Target == "location" && s.GroupEpoch == 2);

        var (back, _) = Listing(host, on, on.Change2.Manifest.Counter + 2, dropped, on.Change2.Manifest.Groups);
        Assert.Equal(HttpStatusCode.OK, (await PostManifestAsync(on, back)).StatusCode);
    }

    [PostgresFact]
    public async Task ASealResentWithTheKeyADroppedGroupHad_KeepsTheStoredHistorySeal()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var on = await TurnOnAsync(host, moved);
        var location = on.Change2.Manifest.Groups.Single(g => g.Group == "location");
        var (dropped, _) = Listing(host, on, on.Change2.Manifest.Counter + 1, on.Change2.Signed, on.Change2.Manifest.Groups.Where(g => g.Group != "location"));
        Assert.Equal(HttpStatusCode.OK, (await PostManifestAsync(on, dropped)).StatusCode);
        var stored = await LocationSealsAsync(host, on.UserId);

        Assert.Equal(HttpStatusCode.NoContent, (await SendSealsAsync(on.Phone, Seal("location", 1, location.PublicKey))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendSealsAsync(on.Phone, Seal("location", 1, location.PublicKey))).StatusCode);

        var after = await LocationSealsAsync(host, on.UserId);
        Assert.Single(after);
        Assert.Equal(stored.Single().Id, after.Single().Id);
        Assert.Equal(stored.Single().Sealed, after.Single().Sealed);
    }

    [PostgresFact]
    public async Task ARunThatListsAGroupWithOneKeyAndThenAnother_IsRefused_WhenTheFirstKeyHasNoSeal()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var counter = moved.Change2.Manifest.Counter;
        var keys = NewKeys();
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Post, SealsPath, body: SealsBody(keys))).StatusCode);
        var (first, manifest) = Change0(host, moved, counter + 1, moved.Change2.Signed, keys);
        var newer = new ManifestGroupKey("location", 2, PublicOf(NewX25519Private()));
        var (second, _) = Listing(host, moved, counter + 2, first, manifest.Groups.Where(g => g.Group != "location").Append(newer));

        // The newer key's seal replaces the first one's, so only the newest manifest of the run is sealed.
        Assert.Equal(HttpStatusCode.NoContent, (await SendSealsAsync(moved.Phone, Seal("location", 2, newer.PublicKey))).StatusCode);
        await AssertRefusedAsync(await PostManifestAsync(moved, first, second), "seals");

        await using var context = host.Contexts.For(moved.UserId);
        Assert.Equal(counter, await context.PhoneManifests.MaxAsync(r => r.Counter));
    }

    [PostgresFact]
    public async Task ADeviceThatIsNeitherThePinnedPhoneNorTheRecoveryDevice_CannotSendSeals()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var other = await RegularDeviceAsync(host, moved.UserId);
        using (var notices = await other.GetAsync("/sync/v1/notices"))
        {
            Assert.Equal(HttpStatusCode.OK, notices.StatusCode);
        }

        using var refused = await SendSealsAsync(other, Seal("location", 1, PublicOf(NewX25519Private())));

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        await using var context = host.Contexts.For(moved.UserId);
        Assert.False(await context.PhoneKeySeals.AnyAsync(s => s.Target == "location"));
    }

    [PostgresFact]
    public async Task DeletingTheStoredContextDataOnTheWeb_NeedsAFreshPasskey_AndLeavesANotice()
    {
        await using var host = IdentityHost.Start();
        var account = await ApiReadFlows.AccountAsync(host);
        await account.TurnOnContextAsync(host);
        await ApiReadFlows.UploadAsync(host, account.UserId, account.Phone, 2, "location", LocationType);
        using var stale = await IdentityFlows.SignedInAsync(host, account.UserId);
        host.Clock.Advance(TimeSpan.FromMinutes(11));

        using (var late = await stale.PostAsync("/account/context/delete"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, late.StatusCode);
        }

        await using (var context = host.Contexts.For(account.UserId))
        {
            Assert.False(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.ContextDataDeleted));
        }

        using var fresh = await IdentityFlows.SignedInAsync(host, account.UserId);
        Assert.Equal(2, (await fresh.PostForJsonAsync("/account/context/delete")).GetProperty("deleted").GetInt32());
        await using var after = host.Contexts.For(account.UserId);
        Assert.Equal(1, await after.Notices.CountAsync(n => n.Kind == NoticeKind.ContextDataDeleted));
    }

    private static async Task<List<(Guid Id, byte[] Sealed)>> LocationSealsAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return [.. (await context.PhoneKeySeals.AsNoTracking().Where(s => !s.IsRecovery && s.Target == "location").ToListAsync())
            .Select(s => (s.Id, s.Sealed))];
    }

    private static Task<HttpResponseMessage> SendSealsAsync(SyntheticPhone phone, params object[] seals) =>
        phone.SendAsync(HttpMethod.Post, SealsPath, body: new { seals });

    // A paired device the way enrolment records one (row with its keyed token hash, and the grant file), as a phone-keyed
    // account has no web pairing to make one.
    private static async Task<SyntheticPhone> RegularDeviceAsync(IdentityHost host, Guid userId)
    {
        var secret = RandomNumberGenerator.GetBytes(DeviceCredential.SecretBytes);
        var deviceId = Guid.NewGuid();
        using var key = GroupKeys.Create();
        var publicKey = GroupKeys.PublicKeyBytes(key);
        var tokens = host.Factory.Services.GetRequiredService<DeviceTokenKeys>();
        await using (var context = host.Contexts.For(userId))
        {
            context.Devices.Add(new Device
            {
                Id = deviceId, UserId = userId, Model = "Second", OsVersion = "0", CreatedAt = host.Clock.Now,
                ExpiresAt = host.Clock.Now.AddDays(30), PublicKey = publicKey, TokenHash = tokens.Stored(deviceId, userId, DeviceCredential.Hash(secret)),
            });
            await context.SaveChangesAsync();
        }

        host.Factory.Services.GetRequiredService<DeviceGrants>().Grant(deviceId, userId, publicKey);
        return SyntheticPhone.Forged(host, deviceId, secret);
    }

    private static async Task<List<(string Target, long GroupEpoch, byte[] PublicKey)>> SealsAsync(SyntheticPhone reader)
    {
        using var response = await reader.GetAsync(RecoveryPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return [.. body.GetProperty("seals").EnumerateArray().Select(s => (
            s.GetProperty("target").GetString()!, s.GetProperty("groupEpoch").GetInt64(), s.GetProperty("publicKey").GetBytesFromBase64()))];
    }
}
