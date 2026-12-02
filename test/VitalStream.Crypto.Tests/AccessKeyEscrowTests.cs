// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Crypto.Tests;

public sealed class AccessKeyEscrowTests
{
    [Fact]
    public void ASealedAccessKey_OpensOnlyUnderItsRootKeyAccountEpochAndCredential()
    {
        using var root = RootKey.Create();
        using var other = RootKey.Create();
        var (user, id) = (Guid.NewGuid(), Guid.NewGuid());
        var slot = RootSealSlot.Credential(user, 1, id);
        using var access = CredentialAccessKey.Create();

        var sealedKey = access.SealToEscrow(AccessKeyEscrow.PublicKey(root, user, 1), slot);

        using var opened = CredentialAccessKey.OpenEscrowed(root, slot, sealedKey);
        Assert.Equal(access.Bytes.ToArray(), opened.Bytes.ToArray());
        Assert.Equal(AccessKeyEscrow.SealedSize, sealedKey.Length);
        Assert.ThrowsAny<CryptographicException>(() => CredentialAccessKey.OpenEscrowed(other, slot, sealedKey));
        Assert.ThrowsAny<CryptographicException>(() => CredentialAccessKey.OpenEscrowed(root, RootSealSlot.Credential(user, 2, id), sealedKey));
        Assert.ThrowsAny<CryptographicException>(() => CredentialAccessKey.OpenEscrowed(root, RootSealSlot.Credential(user, 1, Guid.NewGuid()), sealedKey));
        Assert.ThrowsAny<CryptographicException>(() => CredentialAccessKey.OpenEscrowed(root, RootSealSlot.Credential(Guid.NewGuid(), 1, id), sealedKey));
        Assert.ThrowsAny<CryptographicException>(() => CredentialAccessKey.OpenWithRootKey(root, slot, sealedKey));
    }

    [Fact]
    public void ThePublicKey_IsStable_AndDiffersPerRootKeyAccountAndEpoch()
    {
        using var root = RootKey.Create();
        using var other = RootKey.Create();
        var user = Guid.NewGuid();
        var key = AccessKeyEscrow.PublicKey(root, user, 1);

        Assert.Equal(key, AccessKeyEscrow.PublicKey(root, user, 1));
        Assert.NotEqual(key, AccessKeyEscrow.PublicKey(other, user, 1));
        Assert.NotEqual(key, AccessKeyEscrow.PublicKey(root, Guid.NewGuid(), 1));
        Assert.NotEqual(key, AccessKeyEscrow.PublicKey(root, user, 2));
    }
}
