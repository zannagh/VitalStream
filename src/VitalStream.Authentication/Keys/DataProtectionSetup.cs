// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Runtime.Versioning;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Apple.KeyRing;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// The host's data protection key ring: keys persist in <see cref="InstanceKeyOptions.DataProtectionDirectory"/> (never
/// the database or the image), so antiforgery tokens survive a restart. Each key is encrypted at rest with
/// AES-256-GCM under a key derived from the instance pepper, and a key that is not encrypted that way is ignored. It
/// reuses the wrapping of the Apple key ring (see <see cref="AppleKeyRingEncryptor"/>) with a key of its own.
/// </summary>
public static class DataProtectionSetup
{
    public const string ApplicationName = "VitalStream";

    public const string KeyLabel = "host-keyring";

    public const string DirectoryRefused =
        "VitalStream:Keys:DataProtectionDirectory must name a directory the host can create and write to (see docs/hosting.md#the-data-volume).";

    public static IServiceCollection AddVitalStreamDataProtection(this IServiceCollection services)
    {
        services.AddDataProtection().SetApplicationName(ApplicationName);

        // The wrapping classes find their key by this type; the Apple key ring uses a container of its own.
        services.AddSingleton(provider =>
            new AppleKeyRingKey(PepperSubkey.Derive(provider.GetRequiredService<InstanceKeys>().Pepper, KeyLabel)));
        services.AddOptions<KeyManagementOptions>()
            .Configure<AppleKeyRingKey, IOptions<InstanceKeyOptions>, ILoggerFactory>((options, key, keyOptions, loggers) =>
            {
                var directory = new DirectoryInfo(keyOptions.Value.DataProtectionDirectory);
                options.XmlRepository = new AppleKeyRingRepository(
                    new FileSystemXmlRepository(directory, loggers),
                    loggers.CreateLogger<AppleKeyRingRepository>(),
                    key,
                    KeyLabel);
                options.XmlEncryptor = new AppleKeyRingEncryptor(key);
            });
        return services;
    }

    /// <summary>Creates the directory (owner only) if needed and proves that a file can be written and removed in it.</summary>
    public static bool CheckDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        try
        {
            if (!Directory.Exists(directory))
            {
                if (OperatingSystem.IsWindows())
                {
                    Directory.CreateDirectory(directory);
                }
                else
                {
                    Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
            }

            if (!OperatingSystem.IsWindows())
            {
                OwnerOnly(directory);
            }

            var probe = Path.Combine(directory, ".write-check-" + Guid.NewGuid().ToString("N"));
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    [UnsupportedOSPlatform("windows")]
    private static void OwnerOnly(string directory)
    {
        File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        foreach (var file in Directory.EnumerateFiles(directory, "*.xml"))
        {
            try
            {
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch (FileNotFoundException)
            {
                // Another host sharing the directory moved or removed it meanwhile.
            }
        }
    }
}
