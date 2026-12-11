// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Passphrase change and rotations through the pages, with the same step-up as the JSON routes.</summary>
public sealed class KeyPageTests
{
    private const string StepUp = "within the last 10 minutes";

    [PostgresFact]
    public async Task PassphraseChange_NeedsARecentPassphrase_AndReplacesTheOldOne()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (old, _) = await AccountSetupFlows.SetUpAsync(host, userId);

        var refused = await ChooseSuggestedAsync(browser, "/security", "change-passphrase");
        var back = await browser.UnlockThroughPageAsync(old, "/unlock?next=security");
        var changed = await ChooseSuggestedAsync(browser, "/security", "change-passphrase");
        var withOld = await browser.UnlockThroughPageAsync(old);
        var withNew = await browser.UnlockThroughPageAsync(changed.Passphrase);

        Assert.Contains(StepUp, refused.Answer.Text, StringComparison.Ordinal);
        Assert.Equal("security", back.Location?.TrimStart('/'));
        Assert.Equal("security?done=passphrase", changed.Answer.Location?.TrimStart('/'));
        Assert.Contains("not right", withOld.Text, StringComparison.Ordinal);
        Assert.Equal("unlock?done=unlocked", withNew.Location?.TrimStart('/'));
        Assert.DoesNotContain(changed.Passphrase, host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task Rotations_NeedARecentPassphrase_AndSaveOnlyAfterTheCode()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (passphrase, _) = await AccountSetupFlows.SetUpAsync(host, userId);

        var groupRefused = await browser.SubmitAsync("/security/keys", "rotate-group", ("Group", "activity"));
        var allRefused = await ChooseSuggestedAsync(browser, "/security/keys", "rotate-all");
        await browser.UnlockThroughPageAsync(passphrase);
        var group = await browser.SubmitAsync("/security/keys", "rotate-group", ("Group", "activity"));
        var all = await ChooseSuggestedAsync(browser, "/security/keys", "rotate-all");
        var code = PageForms.Secret(all.Answer.Html);
        var epochBefore = await KeyEpochAsync(host, userId);
        var confirmed = await ConfirmAsync(browser, code);

        Assert.All([groupRefused, allRefused.Answer], page => Assert.Contains(StepUp, page.Text, StringComparison.Ordinal));
        Assert.Equal("security/keys?done=group", group.Location?.TrimStart('/'));
        Assert.Equal("security?done=keys", confirmed.Location?.TrimStart('/'));
        Assert.Equal(epochBefore + 1, await KeyEpochAsync(host, userId));
        Assert.DoesNotContain(code, (await browser.OpenAsync("/security/keys")).Html, StringComparison.Ordinal);
        Assert.DoesNotContain(code, host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task Recovery_SetsANewPassphrase_AndTellsAWrongCodeFromAnOldSignIn()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (_, recovery) = await AccountSetupFlows.SetUpAsync(host, userId);
        var wrongCode = (recovery[0] == '0' ? "1" : "0") + recovery[1..];

        var wrong = await ChooseSuggestedAsync(browser, "/security/recover", "recover", ("RecoveryCode", wrongCode));
        var right = await ChooseSuggestedAsync(browser, "/security/recover", "recover", ("RecoveryCode", recovery));
        var confirmed = await ConfirmAsync(browser, PageForms.Secret(right.Answer.Html));
        var unlocked = await browser.UnlockThroughPageAsync(right.Passphrase);
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        var late = await ChooseSuggestedAsync(browser, "/security/recover", "recover", ("RecoveryCode", recovery));

        Assert.Contains("recovery code is not right", wrong.Answer.Text, StringComparison.Ordinal);
        Assert.Equal("security?done=keys", confirmed.Location?.TrimStart('/'));
        Assert.Equal("unlock?done=unlocked", unlocked.Location?.TrimStart('/'));
        Assert.Contains("sign-in from the last 10 minutes", late.Answer.Text, StringComparison.Ordinal);
    }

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

    private static async Task<(string Passphrase, PageResult Answer)> ChooseSuggestedAsync(
        Browser browser,
        string path,
        string form,
        params (string Name, string Value)[] more)
    {
        var page = await browser.OpenAsync(path);
        var suggested = PageForms.Secret(page.Html);
        (string, string)[] fields =
        [
            .. more,
            ("Choice.Suggested", suggested),
            ("Choice.OfferToken", PageForms.Hidden(page.Html, "Choice.OfferToken")),
            ("Choice.UseSuggested", "true"),
        ];
        return (suggested, await browser.SubmitAsync(path, form, fields));
    }

    private static Task<PageResult> ConfirmAsync(Browser browser, string code) =>
        browser.SubmitAsync("/security/keys/confirm", "confirm-code", ("LastGroup", code[(code.LastIndexOf('-') + 1)..]));

    private static async Task<int> KeyEpochAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Users.Select(u => u.KeyEpoch).SingleAsync();
    }
}
