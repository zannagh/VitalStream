// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Limits;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Unlock, lock and notices through the pages, with the same limits as the JSON routes.</summary>
public sealed class UnlockPageTests
{
    [PostgresFact]
    public async Task WrongPassphrases_AreCountedAsOnTheJsonRoute()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (passphrase, _) = await AccountSetupFlows.SetUpAsync(host, userId);

        for (var i = 0; i < IdentityLimiters.UnlockFailuresPerWindow; i++)
        {
            var wrong = await browser.UnlockThroughPageAsync("not the passphrase " + i);
            Assert.Contains("not right", wrong.Text, StringComparison.Ordinal);
        }

        var limited = await browser.UnlockThroughPageAsync(passphrase);
        using var json = await browser.PostAsync("/account/unlock", new { passphrase });

        Assert.Contains("Too many attempts", limited.Text, StringComparison.Ordinal);
        Assert.Equal(System.Net.HttpStatusCode.TooManyRequests, json.StatusCode);
    }

    [PostgresFact]
    public async Task Unlock_LocksAgain_AndNeverRedirectsElsewhere()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (passphrase, _) = await AccountSetupFlows.SetUpAsync(host, userId);

        var elsewhere = await browser.UnlockThroughPageAsync(passphrase, "/unlock?next=https%3A%2F%2Fevil.test");
        var open = await browser.OpenAsync("/unlock");
        var locked = await browser.SubmitAsync("/unlock", "lock");

        Assert.Equal("/unlock?done=unlocked", elsewhere.Location);
        Assert.Contains("Data unlocked", open.Text, StringComparison.Ordinal);
        Assert.Equal("/unlock?done=locked", locked.Location);
        Assert.Contains("Data locked", (await browser.OpenAsync("/unlock")).Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task ANotice_IsMarkedReadOnlyWhenUnlocked()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (passphrase, _) = await AccountSetupFlows.SetUpAsync(host, userId);
        var id = Guid.NewGuid();
        await using (var context = host.Contexts.For(userId))
        {
            context.Notices.Add(new Notice { Id = id, UserId = userId, Kind = NoticeKind.PassphraseChanged, CreatedAt = host.Clock.GetUtcNow() });
            await context.SaveChangesAsync();
        }

        var refused = await browser.SubmitAsync("/", "mark-read", ("Notice", id.ToString()));
        await browser.UnlockThroughPageAsync(passphrase);
        var marked = await browser.SubmitAsync("/", "mark-read", ("Notice", id.ToString()));

        Assert.Contains("Unlock first", refused.Text, StringComparison.Ordinal);
        Assert.Contains("The passphrase was changed.", refused.Text, StringComparison.Ordinal);
        Assert.Equal("/", marked.Location);
        Assert.DoesNotContain("Mark as read</button>", (await browser.OpenAsync("/")).Html, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task APendingReset_ShowsABanner_AndIsCancelledOnlyWhenUnlocked()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (passphrase, _) = await AccountSetupFlows.SetUpAsync(host, userId);
        using var requested = await browser.PostAsync("/account/reset", new { confirm = "erase" });
        Assert.Equal(System.Net.HttpStatusCode.Accepted, requested.StatusCode);
        var banner = await browser.OpenAsync("/sessions");

        var refused = await browser.SubmitAsync("/", "cancel-reset");
        await browser.UnlockThroughPageAsync(passphrase);
        var cancelled = await browser.SubmitAsync("/", "cancel-reset");

        Assert.Contains("This account will be erased after", banner.Text, StringComparison.Ordinal);
        Assert.Contains("Unlock first to cancel the reset", refused.Text, StringComparison.Ordinal);
        Assert.Equal("/", cancelled.Location);
        Assert.DoesNotContain("will be erased after", (await browser.OpenAsync("/sessions")).Text, StringComparison.Ordinal);
    }
}
