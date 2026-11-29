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

        // Only antiforgery tokens use this ring. Keys in memory: nothing on disk, and a restart only means a form
        // that was open across it has to be loaded again.
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
    }

    public static void MapVitalStreamUi(this WebApplication app) => app.MapRazorComponents<App>();
}
