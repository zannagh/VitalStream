// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Crypto.Tests;

public sealed class CredentialAccessKeyTests
{
    private static readonly Guid UserId = Guid.Parse("00000000-0000-4000-8000-0000000000a1");

    private static readonly Guid CredentialId = Guid.Parse("00000000-0000-4000-8000-0000000000c1");

    private static readonly WrapHeader AccessHeader = new(UserId, CredentialId, 1);

    [Fact]
    public void SecretWrap_OpensOnlyWithTheSameSecretAccountAndCredential()
    {
        var secret = RandomNumberGenerator.GetBytes(32);
        using var access = CredentialAccessKey.Create();
        var wrapped = access.WrapWithSecret(AccessHeader, secret);

        using var opened = CredentialAccessKey.OpenWithSecret(AccessHeader, secret, wrapped);
        Assert.Equal(Fingerprint(access), Fingerprint(opened));
        Assert.Throws<CryptographicException>(() => CredentialAccessKey.OpenWithSecret(AccessHeader, RandomNumberGenerator.GetBytes(32), wrapped));
        Assert.Throws<CryptographicException>(() => CredentialAccessKey.OpenWithSecret(AccessHeader with { WrapId = Guid.NewGuid() }, secret, wrapped));
        Assert.Throws<CryptographicException>(() => CredentialAccessKey.OpenWithSecret(AccessHeader with { UserId = Guid.NewGuid() }, secret, wrapped));
        Assert.Throws<CryptographicException>(() => CredentialAccessKey.OpenWithSecret(AccessHeader with { KeyEpoch = 2 }, secret, wrapped));
    }

    [Fact]
    public void RootKeySeal_OpensOnlyInItsCredentialSlot()
    {
        using var rootKey = RootKey.Create();
        using var other = RootKey.Create();
        using var access = CredentialAccessKey.Create();
        var slot = RootSealSlot.Credential(UserId, 1, CredentialId);
        var sealedKey = access.SealWithRootKey(rootKey, slot);

        using var opened = CredentialAccessKey.OpenWithRootKey(rootKey, slot, sealedKey);
        Assert.Equal(Fingerprint(access), Fingerprint(opened));
        Assert.Throws<CryptographicException>(() => CredentialAccessKey.OpenWithRootKey(other, slot, sealedKey));
        Assert.Throws<CryptographicException>(() => CredentialAccessKey.OpenWithRootKey(rootKey, RootSealSlot.Credential(UserId, 1, Guid.NewGuid()), sealedKey));
        Assert.Throws<CryptographicException>(() => CredentialAccessKey.OpenWithRootKey(rootKey, RootSealSlot.Credential(UserId, 2, CredentialId), sealedKey));
        Assert.Throws<CryptographicException>(() => CredentialAccessKey.OpenWithRootKey(rootKey, RootSealSlot.Group(UserId, 1, "vitals", 0), sealedKey));
    }

    [Fact]
    public void CredentialSlot_HoldsNoPrivateKey_AndGroupSlotsHoldNoAccessKey()
    {
        using var rootKey = RootKey.Create();
        using var groupKey = GroupKeys.Create();
        using var access = CredentialAccessKey.Create();
        var slot = RootSealSlot.Credential(UserId, 1, CredentialId);

        Assert.Throws<ArgumentException>(() => rootKey.SealPrivateKey(groupKey, slot));
        Assert.Throws<ArgumentException>(() => access.SealWithRootKey(rootKey, RootSealSlot.Group(UserId, 1, "vitals", 1)));
        var sealedGroup = rootKey.SealPrivateKey(groupKey, RootSealSlot.Group(UserId, 1, "vitals", 1));
        Assert.Throws<CryptographicException>(() => rootKey.OpenPrivateKey(slot, sealedGroup));
    }

    [Fact]
    public void GroupWraps_OpenWithTheAccessKey_NotWithTheSecret_AndNotAsTheAccessWrap()
    {
        var secret = RandomNumberGenerator.GetBytes(32);
        using var access = CredentialAccessKey.Create();
        using var groupKey = GroupKeys.Create();
        var header = new WrapHeader(UserId, Guid.NewGuid(), 1);
        var wrapped = access.WrapGroupKey(groupKey, header, CredentialId, "vitals", 3);

        using var opened = access.UnwrapGroupKey(header, CredentialId, "vitals", 3, wrapped);
        Assert.Equal(GroupKeys.PublicKeyBytes(groupKey), GroupKeys.PublicKeyBytes(opened));
        Assert.Throws<CryptographicException>(() => CredentialWraps.UnwrapGroupKey(header, secret, CredentialId, "vitals", 3, wrapped));
        Assert.Throws<CryptographicException>(() => access.UnwrapGroupKey(header, CredentialId, "vitals", 4, wrapped));
        Assert.Throws<CryptographicException>(() => access.UnwrapGroupKey(header, CredentialId, "sleep", 3, wrapped));

        var accessWrap = access.WrapWithSecret(new WrapHeader(UserId, header.WrapId, 1), secret);
        Assert.Throws<CryptographicException>(() => CredentialWraps.UnwrapGroupKey(header, secret, header.WrapId, "vitals", 0, accessWrap));
    }

    private static string Fingerprint(CredentialAccessKey access) => Convert.ToHexString(access.Bytes);
}
