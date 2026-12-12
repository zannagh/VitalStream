// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Limits;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.AccountSetupFlows;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;

namespace VitalStream.Web.Tests.Devices;

[Trait("Db", "Postgres")]
public sealed class CredentialRotationTests
{
    [PostgresFact]
    public async Task Rotation_KeepsTheCurrentSecretUntilThePendingOneIsUsed_AndRepeatsAreHarmless()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        var next = RandomNumberGenerator.GetBytes(DeviceCredential.SecretBytes);

        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/notices", next)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/notices", next)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/notices")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await phone.GetAsync("/sync/v1/notices", RandomNumberGenerator.GetBytes(32))).StatusCode);
        Assert.Contains("DeviceSecretConflict", await NoticeKindsAsync(browser));

        var old = phone.Credential;
        phone.Pending = next;
        await phone.RotateAsync();
        var device = await DeviceAsync(host, userId, phone.DeviceId);
        Assert.Equal(1, device.TokenGeneration);
        Assert.Null(device.PendingTokenHash);
        Assert.Equal(host.Clock.GetUtcNow() + DevicePolicy.CredentialLifetime, device.ExpiresAt, TimeSpan.FromMilliseconds(1));

        // In flight when it was replaced: still accepted for a while, but it cannot propose a successor.
        var fromOld = RandomNumberGenerator.GetBytes(32);
        Assert.Equal(HttpStatusCode.OK, (await phone.SendAsync(HttpMethod.Get, "/sync/v1/notices", old, fromOld)).StatusCode);
        Assert.Null((await DeviceAsync(host, userId, phone.DeviceId)).PendingTokenHash);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/notices")).StatusCode);
    }

    [PostgresFact]
    public async Task ParallelSyncs_ProposeAndPromoteOnce()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var next = RandomNumberGenerator.GetBytes(DeviceCredential.SecretBytes);

        var proposals = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => phone.GetAsync("/sync/v1/notices", next)));
        Assert.All(proposals, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var old = phone.Credential;
        phone.Pending = next;
        await phone.RotateAsync();
        var mixed = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(i => phone.SendAsync(HttpMethod.Get, "/sync/v1/notices", i % 2 == 0 ? old : null)));

        Assert.All(mixed, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, (await DeviceAsync(host, userId, phone.DeviceId)).TokenGeneration);
    }

    [PostgresFact]
    public async Task ReplacedSecret_AfterItsGrace_UnpairsTheDeviceWithANotice()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        var old = DeviceCredential.Format(phone.DeviceId, await phone.RotateAsync());
        host.Clock.Advance(DevicePolicy.RetiredGrace);

        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Get, "/sync/v1/notices", old)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/sync/v1/notices")).StatusCode);
        Assert.NotNull((await DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
        Assert.Contains("DeviceSecretReused", await NoticeKindsAsync(browser));
    }

    [PostgresFact]
    public async Task ReplacedSecret_DoesNotUnpairTheLastDevice_WhileAResetIsPending()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        var old = DeviceCredential.Format(phone.DeviceId, await phone.RotateAsync());
        Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsync("/account/reset", new { confirm = "erase" })).StatusCode);
        host.Clock.Advance(DevicePolicy.RetiredGrace);

        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Get, "/sync/v1/notices", old)).StatusCode);

        Assert.Null((await DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
        Assert.Contains("DeviceSecretReused", await NoticeKindsAsync(browser));
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/reset")).StatusCode);
    }

    [PostgresFact]
    public async Task Credential_ExpiresWithoutRotation_AndWrongOrMalformedOnesAreRefused()
    {
        await using var host = IdentityHost.Start();
        var (_, _, phone) = await PairedAsync(host);
        var guessed = DeviceCredential.Format(phone.DeviceId, RandomNumberGenerator.GetBytes(32));

        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Get, "/sync/v1/notices", guessed)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Get, "/sync/v1/notices", phone.Credential.ToUpperInvariant())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/notices")).StatusCode);
        host.Clock.Advance(DevicePolicy.CredentialLifetime);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/sync/v1/notices")).StatusCode);
    }

    [PostgresFact]
    public async Task CorrectCredential_IsAccepted_EvenAfterTheAddressUsedUpItsFailures()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, phone) = await PairedAsync(host);
        for (var i = 0; i < IdentityLimiters.UnknownCredentialsPerWindow; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Get, "/sync/v1/notices", "vsd_garbage")).StatusCode);
        }

        var wrong = DeviceCredential.Format(phone.DeviceId, RandomNumberGenerator.GetBytes(32));
        for (var i = 0; i < IdentityLimiters.DeviceFailuresPerWindow; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Get, "/sync/v1/notices", wrong)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await phone.SendAsync(HttpMethod.Get, "/sync/v1/notices", "vsd_garbage")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await phone.SendAsync(HttpMethod.Get, "/sync/v1/notices", wrong)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/notices")).StatusCode);

        // Conflicting proposals raise one unread notice per device, however many there are.
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/notices", RandomNumberGenerator.GetBytes(32))).StatusCode);
        var conflicts = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => phone.GetAsync("/sync/v1/notices", RandomNumberGenerator.GetBytes(32))));
        Assert.All(conflicts, r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "DeviceSecretConflict"));
    }

    internal static async Task<(Guid UserId, Browser Browser, SyntheticPhone Phone)> PairedAsync(IdentityHost host)
    {
        var (userId, browser, _, phone) = await PairedWithPassphraseAsync(host);
        return (userId, browser, phone);
    }

    internal static async Task<(Guid UserId, Browser Browser, string Passphrase, SyntheticPhone Phone)> PairedWithPassphraseAsync(IdentityHost host)
    {
        var (userId, browser, passphrase, _) = await SetUpAccountAsync(host);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);
        return (userId, browser, passphrase, await SyntheticPhone.PairAsync(host, browser));
    }

    internal static async Task<Device> DeviceAsync(IdentityHost host, Guid userId, Guid deviceId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Devices.AsNoTracking().SingleAsync(d => d.Id == deviceId);
    }
}
