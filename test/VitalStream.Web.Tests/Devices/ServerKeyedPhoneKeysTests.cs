// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.PhoneAccounts;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// How the phone-key surfaces answer an account whose server holds the keys (or one that still carries a server
/// manifest): they create server-keyed accounts and go with the server-keyed core.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedPhoneKeysTests
{
    private const string Path = "/sync/v1/phone-manifest";

    [PostgresFact]
    public async Task ServerAccount_GetsNotFound_AndItsManifestAnswerIsUnchanged()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);

        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync(ManifestRead)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await phone.GetAsync(Path)).StatusCode);

        await ClearKeysAsync(host, userId);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync(ManifestRead)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);
    }

    [PostgresFact]
    public async Task PhoneAccount_WithServerKeys_GetsConflict()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        await SetAuthorityAsync(host, userId, KeyAuthority.Phone);

        Assert.Equal(HttpStatusCode.Conflict, (await phone.GetAsync(ManifestRead)).StatusCode);
    }

    [PostgresFact]
    public async Task ServerAccount_HasNoPhoneChain_NoPhoneHistory_AndNoRecoveryQr()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _, phone) = await PairedWithPassphraseAsync(host);

        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync($"{Path}/chain?after=0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync("/sync/v1/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsync(RecoveryFlows.QrPath)).StatusCode);
    }

    [PostgresFact]
    public async Task IntakeOnOtherAccounts_GetsNotFound_OrHandover_OrUnavailableWhenAnchored()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        using var chain = new SyntheticPhoneChain(userId);
        var genesis = chain.Genesis(host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 60_000);

        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(phone, genesis)).StatusCode);
        await SetAuthorityAsync(host, userId, KeyAuthority.Phone);
        using var handover = await PostAsync(phone, genesis);
        Assert.Equal(HttpStatusCode.Conflict, handover.StatusCode);
        Assert.Equal(PhoneIntakeResult.HandoverReason, (await handover.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString());

        // No manifest, but the anchor holds one and saw no reset: no genesis is taken.
        await ClearKeysAsync(host, userId);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PostAsync(phone, genesis)).StatusCode);
    }

    [PostgresFact]
    public async Task AccountNotReady_GetsNoPairingCode_AndAPairingCodeFromBeforeEnrolsNoPhone()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await PairedAsync(host);
        var code = (await browser.PostForJsonAsync("/account/devices/pairing")).GetProperty("code").GetString()!;
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.AccountState, AccountState.AwaitingPhone));
        }

        using var pairing = await browser.PostAsync("/account/devices/pairing");
        using var phone = SyntheticPhone.Unenrolled(host);
        using var enrolled = await phone.EnrollAsync(code);

        Assert.NotEqual(HttpStatusCode.OK, pairing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, enrolled.StatusCode);
    }

    private static Task<HttpResponseMessage> PostAsync(SyntheticPhone phone, byte[] manifest) =>
        phone.SendAsync(HttpMethod.Post, Path, body: new { manifests = new[] { manifest } });

    private static async Task SetAuthorityAsync(IdentityHost host, Guid userId, KeyAuthority authority)
    {
        await using var context = host.Contexts.For(userId);
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.KeyAuthority, authority));
    }

    // What a carried-out reset leaves in the database: no identity key and no manifest.
    private static async Task ClearKeysAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        await context.Users.ExecuteUpdateAsync(u => u
            .SetProperty(x => x.IdentityPublicKey, (byte[]?)null)
            .SetProperty(x => x.Manifest, (byte[]?)null));
    }
}
