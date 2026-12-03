// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;

namespace VitalStream.Web.Tests;

/// <summary>A synthetic instance key file (random pepper and queue-signing seed) shared by the test hosts of one run.</summary>
internal static class TestKeyFile
{
    private static readonly Lazy<string> File = new(Write);

    private static readonly Lazy<string> Anchors = new(() => WriteLines($"{{\"{Guid.NewGuid()}\":{{}}}}"));

    private static readonly Lazy<string> DeviceGrants = new(() => WriteLines("{}"));

    private static readonly Lazy<string> Grants = new(() => WriteLines("{}"));

    private static readonly Lazy<string> DataProtection = new(() =>
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vitalstream-dp-" + Guid.NewGuid().ToString("N")));

    public static string Path => File.Value;

    /// <summary>Gets a data protection key ring directory (created by the host) shared by the test hosts of one run.</summary>
    public static string DataProtectionPath => DataProtection.Value;

    /// <summary>Gets an anchor file with one empty entry (one without any counts as lost) for hosts without a database, which never write it.</summary>
    public static string AnchorPath => Anchors.Value;

    /// <summary>Gets an empty device grant file for hosts without a database.</summary>
    public static string DeviceGrantPath => DeviceGrants.Value;

    /// <summary>Gets an empty write grant file for hosts without a database.</summary>
    public static string WriteGrantPath => Grants.Value;

    /// <summary>A key file with the given lines, in a fresh directory, for tests of the file format.</summary>
    public static string WriteLines(params string[] lines)
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vitalstream-keys-" + Guid.NewGuid().ToString("N"));
        System.IO.File.WriteAllLines(path, lines);
        if (!OperatingSystem.IsWindows())
        {
            System.IO.File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        return path;
    }

    public static string[] ValidLines() =>
    [
        "pepper-id=test-1",
        "pepper=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        "qsk=" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
    ];

    private static string Write() => WriteLines(ValidLines());
}
