// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Hosting;

/// <summary>
/// Ends the process after an unhandled exception, such as a refused setting at startup. As process 1 in a container,
/// the runtime's own abort leaves the process running, so nothing would restart it or report it as failed.
/// </summary>
public static class CrashExit
{
    private const int ExitCode = 1;

    public static void Register()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, arguments) =>
        {
            // The same text the runtime would print; this replaces its abort, so it has to be written here.
            Console.Error.WriteLine($"Unhandled exception. {arguments.ExceptionObject}");
            Environment.Exit(ExitCode);
        };
    }
}
