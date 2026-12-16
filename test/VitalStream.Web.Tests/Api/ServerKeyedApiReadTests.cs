// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Api.ApiReadFlows;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Api;

/// <summary>
/// API reads of an account whose server holds the keys: the server wraps every epoch for the credential, so earlier samples
/// still open after a rotation, and a group whose wrap is gone is not read. They create server-keyed accounts and go with
/// the server-keyed core.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedApiReadTests
{
    [PostgresFact]
    public async Task SamplesOfEarlierGroupEpochs_StillOpen_AfterARotation()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        using var owned = phone;
        var (_, credential) = await CredentialFlows.CreatedAsync(browser, CredentialFlows.Body(read: ["activity"]));
        using var consumer = new SyntheticConsumer(host, credential);
        var before = await UploadAsync(host, userId, phone, 1, marker: "before");
        Assert.True(await AccountSetupFlows.RotateGroupAsync(host, userId, browser, TypeGroup.Activity));
        var after = await UploadAsync(host, userId, phone, 1, marker: "after");

        var page = await OkAsync(consumer, SamplesPath());

        Assert.Equal(before.Concat(after).Order(), Uuids(page.GetProperty("records")).Order());
        Assert.Equal(["after0", "before0"], WebhookDeliveryTests.Open(page).Order(StringComparer.Ordinal));
    }

    [PostgresFact]
    public async Task ScopedGroupWhoseKeyTheSecretNoLongerOpens_IsNotRead()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        using var owned = phone;
        var steps = await UploadAsync(host, userId, phone, 1);
        var hearts = await UploadAsync(host, userId, phone, 1, "vitals", HeartType);
        var (id, credential) = await CredentialFlows.CreatedAsync(browser, CredentialFlows.Body(read: ["activity", "vitals"]));
        using var consumer = new SyntheticConsumer(host, credential);
        await using (var context = host.Contexts.For(userId))
        {
            await context.KeyWraps.Where(w => w.CredentialId == id && w.Group == TypeGroup.Vitals).ExecuteDeleteAsync();
        }

        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(consumer, SamplesPath(HeartType)));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(consumer, "/api/v1/samples/" + hearts[0]));
        Assert.Equal(steps, Uuids((await OkAsync(consumer, ChangesPath())).GetProperty("records")));
        Assert.Equal(["activity"], (await OkAsync(consumer, "/api/v1/sync-status")).GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("group").GetString()));
    }
}
