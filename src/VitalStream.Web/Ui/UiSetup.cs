// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;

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
        builder.Services.AddScoped<ReaderSignOut>();
        builder.Services.AddSingleton<FormNonces>();

        // Persisted, pepper-encrypted keys: antiforgery tokens survive a restart. Apple's sign-in state still has a key
        // ring of its own (a different application name and key), so neither opens the other's payloads.
        builder.Services.AddVitalStreamDataProtection();
    }

    public static void MapVitalStreamUi(this WebApplication app) => app.MapRazorComponents<App>();
}
