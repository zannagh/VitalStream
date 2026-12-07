// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Ui;

/// <summary>The page that starts the move to phone keys: the typed words, the QR once, and cancelling it.</summary>
[Trait("Db", "Postgres")]
public sealed class MovePageTests
{
    [PostgresFact]
    public async Task MovePage_ShowsTheQrOnlyForTheTypedWords_AndCancels()
    {
        await using var host = IdentityHost.Start();
        using var browser = await IdentityFlows.SignedInAsync(host, await IdentityFlows.SeedAccountAsync(host.Contexts));
        var (passphrase, _) = await browser.SetUpThroughPagesAsync();
        await browser.UnlockThroughPageAsync(passphrase, "/unlock?next=security/move");

        var wrong = await browser.SubmitAsync("/security/move", "start-move", ("Confirm", "move my keys"));
        var started = await browser.SubmitAsync("/security/move", "start-move", ("Confirm", "move my keys to my phone"));
        var again = await browser.OpenAsync("/security/move");
        var cancelled = await browser.SubmitAsync("/security/move", "cancel-move");
        var after = await browser.OpenAsync("/security/move");

        Assert.Contains("Type the words exactly", wrong.Text, StringComparison.Ordinal);
        Assert.Contains("Scan this with your phone", started.Text, StringComparison.Ordinal);
        Assert.Contains("<svg class=\"qr\"", started.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("<svg class=\"qr\"", again.Text, StringComparison.Ordinal);
        Assert.Contains("A move is under way", again.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Cancel the move", after.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("can no longer be cancelled", cancelled.Text, StringComparison.Ordinal);
    }
}
