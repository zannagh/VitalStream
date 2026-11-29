// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.DataProtection;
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

    public void Dispose()
    {
        pepper.Dispose();
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static IDataProtector Protector(AppleKeyRing ring) => ring.Provider.CreateProtector(AppleFlowSealer.Purpose);
}
