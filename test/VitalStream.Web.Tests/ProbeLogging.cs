// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Logging;

namespace VitalStream.Web.Tests;

/// <summary>Logs a value in each way a careless caller or a library could.</summary>
internal static class ProbeLogging
{
    public static void WriteEverywhere(ILoggerFactory loggers, string value)
    {
        foreach (var category in new[] { "VitalStream.Probe", "Microsoft.Probe", "ThirdParty.Probe" })
        {
            var logger = loggers.CreateLogger(category);
            using var scope = logger.BeginScope(new Dictionary<string, object> { ["RequestPath"] = value });

            // A named argument, including names that are allow-listed for another category.
            logger.LogError(
                new AggregateException(value, new FormatException(value)),
                "Probe {Sample} {StatusCode} {RouteTemplate} {RequestMethod} {Address}",
                value,
                value,
                value,
                value,
                value);

            // A state that is plain text rather than a template with arguments.
            logger.Log(LogLevel.Warning, new EventId(9, "probe"), value, null, (state, _) => state);
        }

        // A library that passes finished text as its template.
        var library = loggers.CreateLogger("ThirdParty.Probe");
#pragma warning disable CA2254 // The point of the test.
        library.LogWarning($"Failed for {value}");
#pragma warning restore CA2254
    }
}
