// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Account setup through the pages.</summary>
public sealed class SetupPageTests
{
    [PostgresFact]
    public async Task Setup_ShowsTheRecoveryCodeOnce_AndSavesOnlyAfterTheLastGroup()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);

        var (passphrase, answer) = await browser.StartSetupAsync();
        var code = PageForms.Secret(answer.Html);
        var wrong = await browser.SubmitAsync("/setup/confirm", "confirm-code", ("LastGroup", "0000"));

        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Matches("^[0-9A-Z]{4,}(-[0-9A-Z]+)+$", code);
        Assert.DoesNotContain(code, (await browser.OpenAsync("/setup")).Html, StringComparison.Ordinal);
        Assert.Contains("That does not match", wrong.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(code, wrong.Html, StringComparison.Ordinal);
        Assert.Null(await KeyAsync(host, userId));

        var confirmed = await browser.SubmitAsync("/setup/confirm", "confirm-code", ("LastGroup", code[(code.LastIndexOf('-') + 1)..]));

        Assert.Equal("/?done=setup", confirmed.Location);
        Assert.NotNull(await KeyAsync(host, userId));
        Assert.Contains("already has its keys", (await browser.OpenAsync("/setup")).Text, StringComparison.Ordinal);
        using var unlocked = await browser.PostAsync("/account/unlock", new { passphrase });
        Assert.Equal(HttpStatusCode.NoContent, unlocked.StatusCode);
        Assert.DoesNotContain(passphrase, host.Logs.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(code, host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task Setup_WithoutConsentOrWithMismatchedPassphrases_SavesNothing()
    {
        await using var host = IdentityHost.Start();
        using var browser = await IdentityFlows.SignedInAsync(host, await IdentityFlows.SeedAccountAsync(host.Contexts));

        var mismatch = await browser.SubmitAsync("/setup", "setup", ("Name", "Synthetic"), ("Choice.Passphrase", "one thing"), ("Choice.Repeat", "another"));
        var noConsent = await browser.SubmitAsync("/setup", "setup", ("Name", "Synthetic"), ("Choice.Passphrase", "same words"), ("Choice.Repeat", "same words"));

        Assert.Contains("both entries must match", mismatch.Text, StringComparison.Ordinal);
        Assert.Contains("agree to the consent", noConsent.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("same words", noConsent.Html, StringComparison.Ordinal);
    }

    private static async Task<byte[]?> KeyAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Users.Select(u => u.IdentityPublicKey).SingleAsync();
    }
}
