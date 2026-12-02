// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.ComponentModel;
using System.Diagnostics;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>A <c>[Fact]</c> that is reported as skipped when a tool is missing. <c>VITALSTREAM_TEST_PYTHON</c> names another Python.</summary>
public sealed class ToolFactAttribute : FactAttribute
{
    public ToolFactAttribute(string tool, params string[] probe)
    {
        var name = tool == "python3" ? Environment.GetEnvironmentVariable("VITALSTREAM_TEST_PYTHON") ?? tool : tool;
        Skip = Works(name, probe) ? null : $"{tool} (with what it needs) is not installed.";
    }

    private static bool Works(string tool, string[] probe)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(tool, probe) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}
