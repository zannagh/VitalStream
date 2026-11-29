// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Account setup and unlock through the forms.</summary>
internal static class PageSetupFlows
{
    /// <summary>Submits the setup form with the suggested passphrase; the answer shows the recovery code.</summary>
    public static async Task<(string Passphrase, PageResult Answer)> StartSetupAsync(this Browser browser, string name = "Synthetic Member")
    {
        var form = await browser.OpenAsync("/setup");
        var passphrase = PageForms.Secret(form.Html);
        var answer = await browser.SubmitAsync(
            "/setup",
            "setup",
            ("Name", name),
            ("Consent", "true"),
            ("ConsentVersion", PageForms.Hidden(form.Html, "ConsentVersion")),
            ("Choice.Suggested", passphrase),
            ("Choice.OfferToken", PageForms.Hidden(form.Html, "Choice.OfferToken")),
            ("Choice.UseSuggested", "true"));
        return (passphrase, answer);
    }

    /// <summary>A full setup through the pages; returns the passphrase and the recovery code.</summary>
    public static async Task<(string Passphrase, string RecoveryCode)> SetUpThroughPagesAsync(this Browser browser, string name = "Synthetic Member")
    {
        var (passphrase, answer) = await browser.StartSetupAsync(name);
        var code = PageForms.Secret(answer.Html);
        var confirmed = await browser.SubmitAsync("/setup/confirm", "confirm-code", ("LastGroup", code[(code.LastIndexOf('-') + 1)..]));
        Assert.Equal("/?done=setup", confirmed.Location);
        return (passphrase, code);
    }

    public static Task<PageResult> UnlockThroughPageAsync(this Browser browser, string passphrase, string path = "/unlock") =>
        browser.SubmitAsync(path, "unlock", ("Passphrase", passphrase));
}
