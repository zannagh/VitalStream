// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Sessions and sign-out through the page.</summary>
public sealed class SessionsPageTests
{
    [PostgresFact]
    public async Task Sessions_CanBeEnded_AndSignOutEndsThisOne()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        using var other = await IdentityFlows.SignedInAsync(host, userId);
        var listed = await browser.OpenAsync("/sessions");
        var handle = PageForms.Hidden(listed.Html.Replace("<button", "<input", StringComparison.Ordinal), "Session");

        var ended = await browser.SubmitAsync("/sessions", "end-session", ("Session", handle));
        var otherAfter = await other.OpenAsync("/");
        var signedOut = await browser.SubmitAsync("/sessions", "sign-out");

        Assert.Equal("sessions", ended.Location?.TrimStart('/'));
        Assert.Equal("/signin", otherAfter.Location);
        Assert.Equal("/signin", signedOut.Location);
        Assert.Null(browser.Session);
    }
}
