// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Ui;

/// <summary>A form token belongs to the session it was served to.</summary>
public sealed class AntiforgerySessionTests
{
    [PostgresFact]
    public async Task ATokenOfOneSession_IsRefusedForAnother_AlsoOfTheSameAccount()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        using var later = await IdentityFlows.SignedInAsync(host, userId);
        var page = await browser.OpenAsync("/sessions");
        KeyValuePair<string, string>[] stale =
            [KeyValuePair.Create("_handler", "sign-out"), KeyValuePair.Create(PageForms.TokenField, PageForms.Token(page.Html))];

        // The same browser, still holding the antiforgery cookie, now with a newer session.
        var firstSession = browser.Session;
        browser.Session = later.Session;
        using var refused = await browser.PostFormAsync("/sessions", stale);
        browser.Session = firstSession;
        using var accepted = await browser.PostFormAsync("/sessions", stale);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, accepted.StatusCode);
    }
}
