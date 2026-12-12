// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Ui;

/// <summary>The reset through its page, with the same step-up as the JSON route.</summary>
public sealed class ResetPageTests
{
    [PostgresFact]
    public async Task AReset_NeedsTheWordAndAFreshSignIn_ButNoPassphrase()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        await AccountSetupFlows.SetUpAsync(host, userId);

        var wrongWord = await browser.SubmitAsync("/security/reset", "reset", ("Confirm", "yes"));
        var requested = await browser.SubmitAsync("/security/reset", "reset", ("Confirm", "erase"));
        var banner = await browser.OpenAsync("/security");
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        var late = await browser.SubmitAsync("/security/reset", "reset", ("Confirm", "erase"));
        using var json = await browser.PostAsync("/account/reset", new { confirm = "erase" });

        Assert.Contains("Type the word exactly", wrongWord.Text, StringComparison.Ordinal);
        Assert.Equal("security/reset?done=requested", requested.Location?.TrimStart('/'));
        Assert.Contains("will be erased after", banner.Text, StringComparison.Ordinal);
        Assert.Contains("sign-in from the last 10 minutes", late.Text, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, json.StatusCode);
    }
}
