// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Logging;

/// <summary>Replaces every log provider with the allow-list provider.</summary>
public static class LoggingSetup
{
    private const string FrameworkCategory = "Microsoft.AspNetCore";

    public static void AddVitalStreamLogging(this WebApplicationBuilder builder)
    {
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(new LogOutput(Console.Out));
        builder.Services.AddSingleton<ILoggerProvider, AllowListLoggerProvider>();

        // A filter added in code beats configuration, so add the quiet default only when nothing is configured.
        if (builder.Configuration[$"Logging:LogLevel:{FrameworkCategory}"] is null)
        {
            builder.Logging.AddFilter(FrameworkCategory, LogLevel.Warning);
        }
    }
}
