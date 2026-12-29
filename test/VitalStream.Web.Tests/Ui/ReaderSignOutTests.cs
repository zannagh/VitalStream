// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Sealed;
using VitalStream.Web.Ui;

namespace VitalStream.Web.Tests.Ui;

/// <summary>
/// When this browser's reader ends with a session (docs/web-reading.md): only the answer to an explicit sign-out stops it
/// on the server and tells the browser to delete it, and a deleted account's browser is told on its next page.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ReaderSignOutTests
{
    [PostgresFact]
    public async Task SignOut_StopsTheNamedReader_AndSignalsOnce_NotInTheAddress()
    {
        await using var host = IdentityHost.Start();
        var reader = await SealedReadFlows.GrantedAsync(host);
        using var chain = reader.Chain;
        var page = await reader.Browser.OpenAsync("/sessions");

        var signedOut = await reader.Browser.SubmitAsync("/sessions", "sign-out", ("ReaderGrant", reader.GrantId.ToString()));

        Assert.Contains($"data-sign-out data-user-id=\"{reader.UserId}\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("src=\"/js/sealed/sign-out.js\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("sealed copy", page.Html, StringComparison.OrdinalIgnoreCase);
        MarkupAssert.NothingInline(page.Html);
        Assert.Equal("/signin", signedOut.Location);
        Assert.Null(reader.Browser.Session);
        Assert.True(await StoppedAsync(host, reader));
        var line = reader.Browser.LastSetCookieFor(ReaderForgetSignal.CookieName)!;
        Assert.Contains("max-age=34560000", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("httponly", line, StringComparison.OrdinalIgnoreCase);
    }

    [PostgresTheory]
    [InlineData("not a grant")]
    [InlineData("")]
    [InlineData("00000000-0000-4000-8000-0000000000ff")]
    public async Task SignOut_WithoutAReaderToStop_StillSignsOutAndSignals(string named)
    {
        await using var host = IdentityHost.Start();
        var reader = await SealedReadFlows.GrantedAsync(host);
        using var chain = reader.Chain;

        var signedOut = await reader.Browser.SubmitAsync("/sessions", "sign-out", ("ReaderGrant", named));

        Assert.Equal("/signin", signedOut.Location);
        Assert.Null(reader.Browser.Session);
        Assert.Equal("1", Signal(reader.Browser));
        Assert.False(await StoppedAsync(host, reader));
    }

    [PostgresFact]
    public async Task SignOut_WhoseStopFails_StillSignsOutAndSignals()
    {
        await using var host = IdentityHost.Start();
        var reader = await SealedReadFlows.GrantedAsync(host);
        using var chain = reader.Chain;
        await using (var admin = host.Database.CreateContextWithoutRetries(null))
        {
            await admin.Database.ExecuteSqlRawAsync(
                """
                CREATE FUNCTION refuse_stop() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'synthetic failure'; END $$;
                CREATE TRIGGER refuse_stop BEFORE UPDATE ON browser_grants FOR EACH ROW EXECUTE FUNCTION refuse_stop();
                """);
        }

        var signedOut = await reader.Browser.SubmitAsync("/sessions", "sign-out", ("ReaderGrant", reader.GrantId.ToString()));

        Assert.Equal("/signin", signedOut.Location);
        Assert.Null(reader.Browser.Session);
        Assert.Equal("1", Signal(reader.Browser));
        Assert.False(await StoppedAsync(host, reader));
        Assert.Contains("A sign-out could not stop", host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task NothingButTheSignOutForm_Signals()
    {
        await using var host = IdentityHost.Start();
        var reader = await SealedReadFlows.GrantedAsync(host);
        using var chain = reader.Chain;
        var browser = reader.Browser;
        using var other = await IdentityFlows.SignedInAsync(host, reader.UserId);

        // Ending another session, there and here; a link; a form post without the page's token.
        var listed = await browser.OpenAsync("/sessions");
        var handle = PageForms.Hidden(listed.Html.Replace("<button", "<input", StringComparison.Ordinal), "Session");
        Assert.Equal("/sessions", (await browser.SubmitAsync("/sessions", "end-session", ("Session", handle))).Location);
        Assert.Equal("/signin", (await other.OpenAsync("/sessions")).Location);
        await other.OpenAsync("/signin");
        await browser.OpenAsync("/sessions?handler=sign-out&_handler=sign-out");
        using var forged = await browser.PostFormAsync("/sessions", [KeyValuePair.Create("_handler", "sign-out")]);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);

        // The session idles out: the next page is the sign-in page.
        host.Clock.Advance(SessionPolicy.IdleTimeout);
        Assert.Equal("/signin", (await browser.OpenAsync("/data")).Location);
        await browser.OpenAsync("/signin");

        Assert.Null(browser.Session);
        Assert.Null(browser.LastSetCookieFor(ReaderForgetSignal.CookieName));
        Assert.Null(other.LastSetCookieFor(ReaderForgetSignal.CookieName));
        Assert.False(await StoppedAsync(host, reader));
    }

    [PostgresFact]
    public async Task DeletedAccount_SignalsOnTheBrowsersNextPage_NotBefore_AndACancelledDeletionNever()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, _) = await Devices.PhoneSetupFlows.ReadyAsync(host);
        await DeletionRequestTests.RequestAsync(browser);
        await browser.OpenAsync("/");
        Assert.NotNull(browser.Cookie(ReaderDeletionMiddleware.CookieName));
        Assert.DoesNotContain(userId.ToString("N"), browser.Cookie(ReaderDeletionMiddleware.CookieName)!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/account/deletion")).StatusCode);
        await browser.OpenAsync("/");
        Assert.Null(browser.Cookie(ReaderDeletionMiddleware.CookieName));

        await DeletionRequestTests.RequestAsync(browser);
        await browser.OpenAsync("/");
        host.Clock.Advance(AccountDeletion.Delay);
        await browser.OpenAsync("/signin");
        Assert.Null(Signal(browser));

        await DeletionWorkerTests.RunWorkerAsync(host);
        await browser.OpenAsync("/signin");

        Assert.Equal("1", Signal(browser));
        Assert.Null(browser.Cookie(ReaderDeletionMiddleware.CookieName));
    }

    private static string? Signal(Browser browser) => browser.Cookie(ReaderForgetSignal.CookieName);

    private static async Task<bool> StoppedAsync(IdentityHost host, GrantedReader reader)
    {
        await using var context = host.Contexts.For(reader.UserId);
        return await context.BrowserGrants.AnyAsync(g => g.Id == reader.GrantId && g.StoppedAt != null);
    }
}
