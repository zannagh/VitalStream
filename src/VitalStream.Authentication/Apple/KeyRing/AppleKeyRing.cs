// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Apple.KeyRing;

/// <summary>
/// A data protection key ring of its own for sealing Sign in with Apple state, kept in
/// <see cref="AppleOptions.KeyRingDirectory"/> (persistent, outside the database and its backups) and encrypted at rest
/// with a key derived from the instance pepper (a key not encrypted that way is ignored, see
/// <see cref="AppleKeyRingRepository"/>). It lives in a separate container with its own application name, so
/// the host's default data protection (antiforgery) and its keys are untouched, and neither key ring opens the
/// other's payloads.
/// </summary>
public sealed class AppleKeyRing : IDisposable
{
    public const string ApplicationName = "VitalStream.Apple";

    private readonly ServiceProvider container;

    public AppleKeyRing(string directory, Pepper pepper, ILogger<AppleKeyRing>? logger = null)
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

        var key = new AppleKeyRingKey(PepperSubkey.Derive(pepper, AppleKeyRingKey.Label));
        AppleKeyRingMigration.SealLegacyKeys(directory, key, logger ?? NullLogger<AppleKeyRing>.Instance);
        var services = new ServiceCollection();
        services.AddSingleton(key);
        services.AddDataProtection()
            .SetApplicationName(ApplicationName);
        var repository = new AppleKeyRingRepository(
            new FileSystemXmlRepository(new DirectoryInfo(directory), NullLoggerFactory.Instance),
            logger ?? NullLogger<AppleKeyRing>.Instance,
            key,
            AppleKeyRingKey.Label);
        services.Configure<KeyManagementOptions>(options =>
        {
            options.XmlRepository = repository;
            options.XmlEncryptor = new AppleKeyRingEncryptor(key);
        });
        container = services.BuildServiceProvider();
        Provider = container.GetRequiredService<IDataProtectionProvider>();
        Key = key;
    }

    public IDataProtectionProvider Provider { get; }

    private AppleKeyRingKey Key { get; }

    public void Dispose()
    {
        container.Dispose();
        CryptographicOperations.ZeroMemory(Key.Value);
    }
}
