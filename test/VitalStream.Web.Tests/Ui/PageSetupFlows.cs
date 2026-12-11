// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Unlock through the form.</summary>
internal static class PageSetupFlows
{
    public static Task<PageResult> UnlockThroughPageAsync(this Browser browser, string passphrase, string path = "/unlock") =>
        browser.SubmitAsync(path, "unlock", ("Passphrase", passphrase));
}
