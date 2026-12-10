// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>The setup phone's grant: setup, the phone manifest and notices, and nothing else.</summary>
[Trait("Db", "Postgres")]
public sealed class SetupPhoneScopeTests
{
    [PostgresFact]
    public async Task SetupPhone_ReadsTheNoManifestAnswerAndNotices()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (_, browser) = await PhoneSetupFlows.OwnerAsync(host);
        using var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);

        using var manifest = await phone.GetAsync(PhoneAccounts.ManifestRead);
        using var notices = await phone.GetAsync("/sync/v1/notices");
        using var setup = await phone.SendAsync(HttpMethod.Post, "/sync/v1/setup/complete", body: new { });

        Assert.Equal(HttpStatusCode.OK, manifest.StatusCode);
        Assert.Contains("\"manifest\":null", await manifest.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, notices.StatusCode);

        // Let through to the setup's completion, which refuses a body without a manifest.
        Assert.Equal(HttpStatusCode.BadRequest, setup.StatusCode);
    }

    [PostgresTheory]
    [InlineData("GET", "/sync/v1/manifest")]
    [InlineData("GET", "/sync/v1/phone-manifest/chain")]
    [InlineData("POST", "/sync/v1/phone-manifest")]
    [InlineData("POST", "/sync/v1/notices/x")]
    [InlineData("POST", "/sync/v1/batches")]
    [InlineData("POST", "/sync/v1/deletes")]
    [InlineData("GET", "/sync/v1/writes")]
    [InlineData("GET", "/sync/v1/recovery")]
    [InlineData("POST", "/sync/v1/device/confirm")]
    [InlineData("PUT", "/sync/v1/push-token")]
    [InlineData("DELETE", "/sync/v1/device")]
    [InlineData("POST", "/sync/v1/handoff/change")]
    [InlineData("POST", "/sync/v1/credential-grants")]
    public async Task SetupPhone_IsRefusedEverythingElse(string method, string path)
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (_, browser) = await PhoneSetupFlows.OwnerAsync(host);
        using var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);

        using var response = await phone.SendAsync(new HttpMethod(method), path, body: new { });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
