// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Apple;
using VitalStream.Authentication.Apple.KeyRing;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Web.Tests.Apple;

/// <summary>The dedicated key ring: persistent across restarts, encrypted at rest under the pepper, separate from the host's.</summary>
public sealed class AppleKeyRingTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "vitalstream-apple-keyring-" + Guid.NewGuid().ToString("N"));

    private readonly Pepper pepper = Pepper.Create("synthetic-pepper");

    [Fact]
    public void SealedState_OpensAfterARestart()
    {
        string sealedText;
        using (var ring = new AppleKeyRing(directory, pepper))
        {
            sealedText = Protector(ring).Protect("synthetic state");
        }

        using var restarted = new AppleKeyRing(directory, pepper);
        Assert.Equal("synthetic state", Protector(restarted).Unprotect(sealedText));
    }

    [Fact]
    public void KeyFiles_AreEncryptedAndUselessWithAnotherPepper()
    {
        string sealedText;
        using (var ring = new AppleKeyRing(directory, pepper))
        {
            sealedText = Protector(ring).Protect("synthetic state");
        }

        var files = Directory.GetFiles(directory, "*.xml");
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var xml = File.ReadAllText(file);
            Assert.Contains(AppleKeyRingEncryptor.ElementName, xml, StringComparison.Ordinal);
            Assert.DoesNotContain("<value>", xml, StringComparison.Ordinal);
        }

        using var otherPepper = Pepper.Create("other-pepper");
        using var stranger = new AppleKeyRing(directory, otherPepper);
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => Protector(stranger).Unprotect(sealedText));
    }

    [Fact]
    public void HostDefaultProtection_DoesNotOpenAppleState()
    {
        using var ring = new AppleKeyRing(directory, pepper);
        var sealedText = Protector(ring).Protect("synthetic state");

        var other = new EphemeralDataProtectionProvider().CreateProtector(AppleFlowSealer.Purpose);
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => other.Unprotect(sealedText));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlantedPlaintextKey_IsIgnored(bool namesThePassThroughDecryptor)
    {
        var (planted, sealedText) = PlantKey(namesThePassThroughDecryptor);
        var log = new ListLogger<AppleKeyRing>();

        using var ring = new AppleKeyRing(directory, pepper, log);

        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => Protector(ring).Unprotect(sealedText));
        var fresh = Protector(ring).Protect("synthetic state");
        Assert.Equal("synthetic state", Protector(ring).Unprotect(fresh));
        Assert.Equal(2, Directory.GetFiles(directory, "*.xml").Length);
        Assert.NotEmpty(log.Messages);
        Assert.All(log.Messages, message => Assert.Equal($"Ignored Apple key ring key {planted}: it is not encrypted by this key ring.", message));
    }

    [Fact]
    public void RotatedPepper_SkipsTheKeyAndMintsANewOne()
    {
        string sealedText;
        using (var ring = new AppleKeyRing(directory, pepper))
        {
            sealedText = Protector(ring).Protect("synthetic state");
        }

        using var rotated = Pepper.Create("rotated-pepper");
        var log = new ListLogger<AppleKeyRing>();
        using var next = new AppleKeyRing(directory, rotated, log);

        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => Protector(next).Unprotect(sealedText));
        Assert.Equal("fresh", Protector(next).Unprotect(Protector(next).Protect("fresh")));
        Assert.Equal(2, Directory.GetFiles(directory, "*.xml").Length);
        Assert.NotEmpty(log.Messages);
    }

    [Fact]
    public void KeyFileWithAnotherKeysDescriptor_IsRefused()
    {
        var other = directory + "-other";
        string sealedText;
        using (var ring = new AppleKeyRing(directory, pepper))
        {
            sealedText = Protector(ring).Protect("synthetic state");
        }

        using (var second = new AppleKeyRing(other, pepper))
        {
            _ = Protector(second).Protect("other state");
        }

        try
        {
            var target = Assert.Single(Directory.GetFiles(directory, "*.xml"));
            var donor = XElement.Load(Assert.Single(Directory.GetFiles(other, "*.xml")));
            var swapped = XElement.Load(target);
            swapped.Element("descriptor")!.ReplaceWith(donor.Element("descriptor")!);
            swapped.Save(target);

            var log = new ListLogger<AppleKeyRing>();
            using var restarted = new AppleKeyRing(directory, pepper, log);

            Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => Protector(restarted).Unprotect(sealedText));
            Assert.NotEmpty(log.Messages);
        }
        finally
        {
            Directory.Delete(other, recursive: true);
        }
    }

    [Fact]
    public void ExtendedExpiry_IsRefused()
    {
        string sealedText;
        using (var ring = new AppleKeyRing(directory, pepper))
        {
            sealedText = Protector(ring).Protect("synthetic state");
        }

        var file = Assert.Single(Directory.GetFiles(directory, "*.xml"));
        var key = XElement.Load(file);
        key.SetAttributeValue("expirationDate", "2099-01-01T00:00:00Z");
        key.Save(file);

        var log = new ListLogger<AppleKeyRing>();
        using var restarted = new AppleKeyRing(directory, pepper, log);

        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => Protector(restarted).Unprotect(sealedText));
        Assert.NotEmpty(log.Messages);
    }

    [Fact]
    public void LegacyUnsealedKey_IsSealedOnceAndStillOpensState()
    {
        string sealedText;
        using (var ring = new AppleKeyRing(directory, pepper))
        {
            sealedText = Protector(ring).Protect("synthetic state");
        }

        var file = Assert.Single(Directory.GetFiles(directory, "*.xml"));
        var legacy = XElement.Load(file);
        legacy.SetAttributeValue("vsSeal", null);
        legacy.Save(file);
        Assert.Null(XElement.Load(file).Attribute("vsSeal"));

        using (var migrated = new AppleKeyRing(directory, pepper))
        {
            Assert.Equal("synthetic state", Protector(migrated).Unprotect(sealedText));
        }

        Assert.NotNull(XElement.Load(file).Attribute("vsSeal"));
        Assert.Single(Directory.GetFiles(directory));
        using var again = new AppleKeyRing(directory, pepper);
        Assert.Equal("synthetic state", Protector(again).Unprotect(sealedText));
    }

    [Fact]
    public void LegacyKeyUnderAnotherPepper_StaysUnsealedAndIgnored()
    {
        string sealedText;
        using (var ring = new AppleKeyRing(directory, pepper))
        {
            sealedText = Protector(ring).Protect("synthetic state");
        }

        var file = Assert.Single(Directory.GetFiles(directory, "*.xml"));
        var legacy = XElement.Load(file);
        legacy.SetAttributeValue("vsSeal", null);
        legacy.Save(file);

        using var rotated = Pepper.Create("rotated-pepper");
        using var next = new AppleKeyRing(directory, rotated);

        Assert.Null(XElement.Load(file).Attribute("vsSeal"));
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => Protector(next).Unprotect(sealedText));
    }

    public void Dispose()
    {
        pepper.Dispose();
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Writes a key into the directory the way someone without the pepper could, and seals a payload with it.</summary>
    private (Guid Id, string Sealed) PlantKey(bool namesThePassThroughDecryptor)
    {
        var services = new ServiceCollection();
        services.AddDataProtection()
            .SetApplicationName(AppleKeyRing.ApplicationName)
            .PersistKeysToFileSystem(new DirectoryInfo(directory));
        if (namesThePassThroughDecryptor)
        {
            services.Configure<KeyManagementOptions>(options => options.XmlEncryptor = new NullXmlEncryptor());
        }

        using var stranger = services.BuildServiceProvider();
        var sealedText = stranger.GetRequiredService<IDataProtectionProvider>().CreateProtector(AppleFlowSealer.Purpose).Protect("planted state");
        Assert.Equal("planted state", stranger.GetRequiredService<IDataProtectionProvider>().CreateProtector(AppleFlowSealer.Purpose).Unprotect(sealedText));
        return (Assert.Single(stranger.GetRequiredService<IKeyManager>().GetAllKeys()).KeyId, sealedText);
    }

    private static IDataProtector Protector(AppleKeyRing ring) => ring.Provider.CreateProtector(AppleFlowSealer.Purpose);
}
