// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;

namespace VitalStream.Web.Tests;

/// <summary>
/// Runs the built host as its own process. Only this shows what the runtime itself prints when the process crashes.
/// </summary>
internal static class HostProcess
{
    public static async Task<(int ExitCode, string Output)> RunToExitAsync(
        params (string Name, string Value)[] environment)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = AppContext.BaseDirectory,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "VitalStream.Web.dll"));
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        start.Environment["ConnectionStrings__VitalStream"] = TestHost.UnreachableDatabase;
        start.Environment["VitalStream__Keys__File"] = TestKeyFile.Path;
        start.Environment["VitalStream__Keys__AnchorFile"] = TestKeyFile.AnchorPath;
        start.Environment["VitalStream__Keys__DataProtectionDirectory"] = TestKeyFile.DataProtectionPath;
        start.Environment["VitalStream__Keys__AllowUnlockedMemory"] = "true";
        foreach (var (name, value) in environment)
        {
            start.Environment[name] = value;
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }

        return (process.ExitCode, await output + await error);
    }
}
