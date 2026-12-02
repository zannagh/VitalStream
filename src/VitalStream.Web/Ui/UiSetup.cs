// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.DataProtection;

namespace VitalStream.Web.Ui;

/// <summary>
/// The browser pages: static server rendering only. There is no interactive render mode, so there is no circuit, no
/// WebSocket, no framework script and nothing of an account held between requests.
/// </summary>
public static class UiSetup
{
    public static void AddVitalStreamUi(this WebApplicationBuilder builder)
    {
        builder.Services.AddRazorComponents();
        builder.Services.AddScoped<PageActions>();
        builder.Services.AddSingleton<FormNonces>();

        // This replaces data protection for the WHOLE host, not only for antiforgery, which is its one user today: keys
        // in memory, so a restart only means that a form open across it has to be loaded again. Whatever later has to
        // read protected data after a restart (an external sign-in such as Sign in with Apple, for example) must not use
        // this provider: it needs persisted, encrypted keys of its own, or this registration replaced by such a ring.
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
    }

    public static void MapVitalStreamUi(this WebApplication app) => app.MapRazorComponents<App>();
}
