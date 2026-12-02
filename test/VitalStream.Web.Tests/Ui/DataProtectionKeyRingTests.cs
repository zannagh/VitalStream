// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace VitalStream.Web.Tests.Ui;

/// <summary>The host's data protection keys persist on the files volume, encrypted, and a bad directory stops the start.</summary>
public sealed class DataProtectionKeyRingTests : IDisposable
{
    private const string Setting = "VitalStream:Keys:DataProtectionDirectory";

    private readonly string root = Path.Combine(Path.GetTempPath(), "vitalstream-dp-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ProtectedData_OpensAfterARestartOfTheHost()
    {
        var directory = Path.Combine(root, "ring");
        string sealedText;
        await using (var first = TestHost.Create("Production", (Setting, directory)))
        {
            sealedText = Protector(first).Protect("synthetic state");
        }

        await using var restarted = TestHost.Create("Production", (Setting, directory));
        Assert.Equal("synthetic state", Protector(restarted).Unprotect(sealedText));
    }

    [Fact]
    public async Task KeyFiles_AreEncryptedAtRest()
    {
        var directory = Path.Combine(root, "ring");
        await using (var factory = TestHost.Create("Production", (Setting, directory)))
        {
            _ = Protector(factory).Protect("synthetic state");
        }

        var files = Directory.GetFiles(directory, "key-*.xml");
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var xml = File.ReadAllText(file);
            Assert.Contains("appleKeyRing", xml, StringComparison.Ordinal);
            Assert.DoesNotContain("<value>", xml, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ExistingDirectoryAndKeyFiles_AreMadeOwnerOnly()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var directory = Path.Combine(root, "ring");
        await using (var factory = TestHost.Create("Production", (Setting, directory)))
        {
            _ = Protector(factory).Protect("synthetic state");
        }

        File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
        var key = Assert.Single(Directory.GetFiles(directory, "key-*.xml"));
        File.SetUnixFileMode(key, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        await using var restarted = TestHost.Create("Production", (Setting, directory));
        _ = restarted.Services;

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(directory));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(key));
    }

    [Fact]
    public async Task ExtendedExpiryInAKeyFile_IsRefused()
    {
        var directory = Path.Combine(root, "ring");
        string sealedText;
        await using (var factory = TestHost.Create("Production", (Setting, directory)))
        {
            sealedText = Protector(factory).Protect("synthetic state");
        }

        var file = Assert.Single(Directory.GetFiles(directory, "key-*.xml"));
        var key = System.Xml.Linq.XElement.Load(file);
        key.SetAttributeValue("expirationDate", "2099-01-01T00:00:00Z");
        key.Save(file);

        await using var restarted = TestHost.Create("Production", (Setting, directory));
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => Protector(restarted).Unprotect(sealedText));
    }

    [Fact]
    public async Task MissingDirectory_IsCreated()
    {
        var directory = Path.Combine(root, "a", "b");
        await using var factory = TestHost.Create("Production", (Setting, directory));

        _ = factory.Services;

        Assert.True(Directory.Exists(directory));
    }

    [Fact]
    public async Task UnwritableDirectory_StopsTheStartAndNamesTheSetting()
    {
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "a-file");
        File.WriteAllText(file, "synthetic");
        await using var factory = TestHost.Create("Production", (Setting, Path.Combine(file, "ring")));

        var failure = TestHost.RefusedStart<OptionsValidationException>(factory);

        Assert.Contains(Setting, failure.Message, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static IDataProtector Protector(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory) =>
        factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("synthetic-purpose");
}
