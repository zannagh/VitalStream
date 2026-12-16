// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Context;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Api;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Devices.ContextGroupFlows;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.PhoneKeyFlows;
using static VitalStream.Web.Tests.Devices.RecoveryFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The phone turns context data on: the seals of the new location and device keys first, then a change 0 that lists them.
/// The intake takes no newly listed group without its seal, so a recovery, a new phone and the next kit always have its key.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PhoneContextGroupsTests
{
    private const string LocationType = "VitalStreamContextLocation";

    [PostgresFact]
    public async Task AddingTheContextGroupsWithTheirSeals_TurnsContextOn_SoUploadsAndReadsOfThemGoThrough()
    {
        await using var host = IdentityHost.Start();
        var account = await ApiReadFlows.AccountAsync(host);
        Assert.Equal(new ContextDataState(false, 0), await StateAsync(host, account.UserId));

        await account.TurnOnContextAsync(host);

        await using (var context = host.Contexts.For(account.UserId))
        {
            var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
            Assert.Equal(ContextSwitchState.On, await ContextSwitch.ReadAsync(context, anchors, account.UserId, CancellationToken.None));
        }

        var places = await ApiReadFlows.UploadAsync(host, account.UserId, account.Phone, 2, "location", LocationType);
        Assert.Equal(new ContextDataState(true, 2), await StateAsync(host, account.UserId));
        var body = new
        {
            name = "Synthetic consumer", readGroups = new[] { "location" }, confirmedReadGroups = new[] { "location" },
            readsOwnWrites = false, publicKey = ReceiverKey.PublicText,
        };
        var (id, credential) = await CredentialFlows.CreatedAsync(account.Browser, body);
        await account.GrantAsync(host, id, ["location"]);
        using var consumer = new SyntheticConsumer(host, credential);
        var read = await ApiReadFlows.OkAsync(consumer, ApiReadFlows.SamplesPath(LocationType));
        Assert.Equal(places.Order(), read.GetProperty("records").EnumerateArray().Select(r => r.GetProperty("uuid").GetGuid()).Order());

        // Deleting needs no key: the owner deletes what the phone recorded on the web, with a fresh passkey.
        using var owner = await IdentityFlows.SignedInAsync(host, account.UserId);
        Assert.Equal(2, (await owner.PostForJsonAsync("/account/context/delete")).GetProperty("deleted").GetInt32());
        Assert.Equal(new ContextDataState(true, 0), await StateAsync(host, account.UserId));
    }

    [PostgresFact]
    public async Task AChange0ThatAddsAGroup_IsRefusedWithoutItsSeal_OrWithASealOfAnotherKey_AndTakenOnceItFits()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var keys = NewKeys();
        var (signed, _) = Change0(host, moved, moved.Change2.Manifest.Counter + 1, moved.Change2.Signed, keys);
        await AssertRefusedAsync(await PostManifestAsync(moved, signed), "seals");

        // Seals of other keys (an earlier try) do not fit; sending the right ones replaces them.
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Post, SealsPath, body: SealsBody(NewKeys()))).StatusCode);
        await AssertRefusedAsync(await PostManifestAsync(moved, signed), "seals");
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Post, SealsPath, body: SealsBody(keys))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostManifestAsync(moved, signed)).StatusCode);

        // A lost reply: the same bytes again are taken as stored.
        Assert.Equal(HttpStatusCode.OK, (await PostManifestAsync(moved, signed)).StatusCode);
        await using var context = host.Contexts.For(moved.UserId);
        Assert.Equal(2, await context.PhoneKeySeals.CountAsync(s => s.Target == "location" || s.Target == "device"));
    }

    [PostgresFact]
    public async Task SealsAreTakenOnlyFromThePinnedPhone_WellFormed_AndForGroupsItDoesNotListYet()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var location = PublicOf(NewX25519Private());
        object Body(params object[] seals) => new { seals };
        async Task<HttpStatusCode> SendAsync(SyntheticPhone phone, object body)
        {
            using var response = await phone.SendAsync(HttpMethod.Post, SealsPath, body: body);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(moved.Phone, Body()));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(moved.Phone, Body(new { target = "location", groupEpoch = 1, publicKey = location, @sealed = new byte[79] })));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(moved.Phone, Body(Seal("identity", 1, location))));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(moved.Phone, Body(Seal("weather", 1, location))));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(moved.Phone, Body(Seal("location", 0, location))));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(moved.Phone, Body(Seal("location", 1, location), Seal("location", 2, location))));

        var vitals = moved.Change2.Manifest.Groups.Single(g => g.Group == "vitals");
        await AssertRefusedAsync(
            await moved.Phone.SendAsync(HttpMethod.Post, SealsPath, body: Body(Seal("vitals", vitals.GroupEpoch + 1, location))), "listed");

        // A key the account already used, in any role, cannot come back as a new group's key.
        await AssertRefusedAsync(
            await moved.Phone.SendAsync(HttpMethod.Post, SealsPath, body: Body(Seal("location", 1, vitals.PublicKey))), "listed");

        var recovery = await AddRecoveryDeviceAsync(host, moved);
        Assert.Equal(HttpStatusCode.Forbidden, await SendAsync(recovery, Body(Seal("location", 1, location))));
        await using var context = host.Contexts.For(moved.UserId);
        Assert.False(await context.PhoneKeySeals.AnyAsync(s => s.Target == "location"));
    }

    [PostgresFact]
    public async Task ARecoveryOrANewPhone_ReadsTheContextKeysOnceListed_ButNotSealsOfGroupsNotListedYet()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var recovery = await AddRecoveryDeviceAsync(host, moved);
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Post, SealsPath, body: SealsBody(NewKeys()))).StatusCode);
        Assert.DoesNotContain("location", await SealedTargetsAsync(recovery));

        var on = await TurnOnAsync(host, moved);

        var listed = on.Change2.Manifest.Groups.Where(g => Groups.Contains(g.Group)).ToList();
        foreach (var reader in new[] { recovery, moved.Phone })
        {
            var seals = await SealsAsync(reader);
            Assert.All(listed, g => Assert.Contains(seals, s => s.Target == g.Group && s.GroupEpoch == g.GroupEpoch && s.PublicKey.SequenceEqual(g.PublicKey)));
            Assert.Equal(2, seals.Count(s => Groups.Contains(s.Target)));
        }
    }

    [PostgresFact]
    public async Task TheNextKit_CarriesTheContextGroups_SoContextStaysOn()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var on = await TurnOnAsync(host, moved);

        var rotated = await RotatedAsync(host, on, on.Change2.Manifest.Counter + 1, on.Change2.Signed);

        Assert.Contains(rotated.Change2.Manifest.Groups, g => g.Group == "location" && g.GroupEpoch == 2);
        await using var context = host.Contexts.For(moved.UserId);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        Assert.Equal(ContextSwitchState.On, await ContextSwitch.ReadAsync(context, anchors, moved.UserId, CancellationToken.None));
        Assert.True(await context.PhoneKeySeals.AnyAsync(s => s.Target == "location" && s.KeyEpoch == rotated.Change2.Manifest.KeyEpoch));
    }

    private static async Task<ContextDataState> StateAsync(IdentityHost host, Guid userId)
    {
        using var scope = host.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ContextData>().StateAsync(userId, CancellationToken.None);
    }

    private static async Task<List<string>> SealedTargetsAsync(SyntheticPhone reader) =>
        [.. (await SealsAsync(reader)).Select(s => s.Target)];

    private static async Task<List<(string Target, long GroupEpoch, byte[] PublicKey)>> SealsAsync(SyntheticPhone reader)
    {
        using var response = await reader.GetAsync(RecoveryPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return [.. body.GetProperty("seals").EnumerateArray().Select(s => (
            s.GetProperty("target").GetString()!, s.GetProperty("groupEpoch").GetInt64(), s.GetProperty("publicKey").GetBytesFromBase64()))];
    }
}
