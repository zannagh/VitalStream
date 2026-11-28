// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Devices;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Crypto.Tests;

public sealed class WrapTests
{
    private static readonly WrapHeader Header = new(Guid.Parse("00000000-0000-4000-8000-000000000001"), Guid.NewGuid(), 1);

    [Fact]
    public void KdfRange_AcceptsFloorToCeiling_AndRefusesEverythingOutside()
    {
        KdfParameters.Floor.EnsureAllowed();
        KdfParameters.Default.EnsureAllowed();
        KdfParameters.Ceiling.EnsureAllowed();
        Assert.Throws<CryptographicException>(() => (KdfParameters.Floor with { MemoryKib = KdfParameters.Floor.MemoryKib - 1 }).EnsureAllowed());
        Assert.Throws<CryptographicException>(() => (KdfParameters.Floor with { Iterations = KdfParameters.Floor.Iterations - 1 }).EnsureAllowed());
        Assert.Throws<CryptographicException>(() => (KdfParameters.Ceiling with { MemoryKib = KdfParameters.Ceiling.MemoryKib + 1 }).EnsureAllowed());
        Assert.Throws<CryptographicException>(() => (KdfParameters.Ceiling with { Iterations = KdfParameters.Ceiling.Iterations + 1 }).EnsureAllowed());
        Assert.Throws<CryptographicException>(() => (KdfParameters.Default with { Parallelism = 2 }).EnsureAllowed());
    }

    [Fact]
    public void KdfFloor_IsBelowTheDefault_AndWrapsBetweenThemOpenButAskForARewrap()
    {
        using var pepper = Pepper.Create("p1");
        using var rootKey = RootKey.Create();

        var wrapped = RootKeyWraps.WrapWithPassphrase(rootKey, Header, "synthetic passphrase", pepper, KdfParameters.Floor, new byte[16], nonce: null);
        using var opened = RootKeyWraps.UnwrapWithPassphrase(Header, "synthetic passphrase", KdfParameters.Floor, pepper, wrapped);

        Assert.Equal(Export(rootKey), Export(opened));
        Assert.True(KdfParameters.Floor.NeedsRewrap);
        Assert.True((KdfParameters.Default with { Iterations = 2 }).NeedsRewrap);
        Assert.False(KdfParameters.Default.NeedsRewrap);
        Assert.False(KdfParameters.Ceiling.NeedsRewrap);
    }

    [Fact]
    public void Passphrase_EmptyOrWithUnpairedSurrogates_FailsWithTheSameExceptionAsAWrongOne()
    {
        // Built in code: attribute strings would turn lone surrogates into U+FFFD before the test sees them.
        string[] passphrases = [string.Empty, "synthetic " + (char)0xD800 + " passphrase", "synthetic passphrase " + (char)0xDC00];
        var output = new byte[32];

        foreach (var passphrase in passphrases)
        {
            Assert.Throws<CryptographicException>(() => KekDerivation.Argon2id(passphrase, new byte[16], KdfParameters.Floor, output));
        }
    }

    [Fact]
    public void DisposedSecrets_RefuseUseInsteadOfActingAsZeroBytes()
    {
        var pepper = Pepper.Create("p1");
        var code = RecoveryCode.Create();
        using var rootKey = RootKey.Create();
        pepper.Dispose();
        code.Dispose();

        Assert.Throws<ObjectDisposedException>(() => pepper.Export());
        Assert.Throws<ObjectDisposedException>(() => code.Format());
        Assert.Throws<ObjectDisposedException>(() => RootKeyWraps.WrapWithRecoveryCode(rootKey, Header, code));
        Assert.Throws<ObjectDisposedException>(() => RootKeyWraps.WrapWithPassphrase(rootKey, Header, "synthetic passphrase", pepper, KdfParameters.Floor, new byte[16], nonce: null));
    }

    [Fact]
    public void PassphraseWrap_RoundTrips_AndStoresTheDefaultParametersAndASalt()
    {
        using var pepper = Pepper.Create("p1");
        using var rootKey = RootKey.Create();

        var wrapped = RootKeyWraps.WrapWithPassphrase(rootKey, Header, "synthetic passphrase", pepper);
        using var opened = RootKeyWraps.UnwrapWithPassphrase(Header, "synthetic passphrase", KdfParameters.Default, pepper, wrapped);

        Assert.Equal(16, wrapped.Salt!.Length);
        Assert.Equal(Export(rootKey), Export(opened));
    }

    [Fact]
    public void PassphraseWrap_WithChosenParameters_UsesAFreshSalt_AndRefusesParametersOutsideTheRange()
    {
        using var pepper = Pepper.Create("p1");
        using var rootKey = RootKey.Create();

        var first = RootKeyWraps.WrapWithPassphrase(rootKey, Header, "synthetic passphrase", pepper, KdfParameters.Floor);
        var second = RootKeyWraps.WrapWithPassphrase(rootKey, Header, "synthetic passphrase", pepper, KdfParameters.Floor);
        using var opened = RootKeyWraps.UnwrapWithPassphrase(Header, "synthetic passphrase", KdfParameters.Floor, pepper, first);

        Assert.NotEqual(first.Salt, second.Salt);
        Assert.Equal(Export(rootKey), Export(opened));
        var below = KdfParameters.Floor with { MemoryKib = KdfParameters.Floor.MemoryKib - 1 };
        Assert.Throws<CryptographicException>(() => RootKeyWraps.WrapWithPassphrase(rootKey, Header, "synthetic passphrase", pepper, below));
    }

    [Fact]
    public void TryUnwrapWithRecoveryCode_ReturnsFalseOnlyForAnotherCode()
    {
        using var rootKey = RootKey.Create();
        using var code = RecoveryCode.Create();
        using var other = RecoveryCode.Create();
        var wrapped = RootKeyWraps.WrapWithRecoveryCode(rootKey, Header, code);

        Assert.True(RootKeyWraps.TryUnwrapWithRecoveryCode(Header, code, wrapped, out var opened));
        using (opened)
        {
            Assert.Equal(Export(rootKey), Export(opened));
        }

        Assert.False(RootKeyWraps.TryUnwrapWithRecoveryCode(Header, other, wrapped, out _));
        Assert.Throws<CryptographicException>(() => RootKeyWraps.TryUnwrapWithRecoveryCode(Header, code, wrapped with { Ciphertext = new byte[3] }, out _));
    }

    [Fact]
    public void TryUnwrap_ReturnsFalseOnlyForAWrongPassphrase()
    {
        using var pepper = Pepper.Create("p1");
        using var rootKey = RootKey.Create();
        var wrapped = RootKeyWraps.WrapWithPassphrase(rootKey, Header, "synthetic passphrase", pepper, KdfParameters.Floor);

        Assert.True(RootKeyWraps.TryUnwrapWithPassphrase(Header, "synthetic passphrase", KdfParameters.Floor, pepper, wrapped, out var opened));
        using (opened)
        {
            Assert.Equal(Export(rootKey), Export(opened));
        }

        Assert.False(RootKeyWraps.TryUnwrapWithPassphrase(Header, "synthetic passphrasf", KdfParameters.Floor, pepper, wrapped, out var none));
        Assert.Null(none);
        var below = KdfParameters.Floor with { Iterations = 2 };
        Assert.Throws<CryptographicException>(() => RootKeyWraps.TryUnwrapWithPassphrase(Header, "synthetic passphrase", below, pepper, wrapped, out _));
        var malformed = wrapped with { Nonce = new byte[23] };
        Assert.Throws<CryptographicException>(() => RootKeyWraps.TryUnwrapWithPassphrase(Header, "synthetic passphrase", KdfParameters.Floor, pepper, malformed, out _));
    }

    [Fact]
    public void PassphraseWrap_AcceptsTheComposedAndDecomposedFormOfTheSamePassphrase()
    {
        using var pepper = Pepper.Create("p1");
        using var rootKey = RootKey.Create();
        var parameters = KdfParameters.Default;

        var wrapped = RootKeyWraps.WrapWithPassphrase(rootKey, Header, "Grüße synthetic", pepper, parameters, new byte[16], nonce: null);
        using var opened = RootKeyWraps.UnwrapWithPassphrase(Header, "Grüße synthetic", parameters, pepper, wrapped);

        Assert.Equal(Export(rootKey), Export(opened));
    }

    [Fact]
    public void RecoveryCode_FormatsAndParsesBack()
    {
        using var code = RecoveryCode.Create();

        var text = code.Format();
        using var parsed = RecoveryCode.Parse(text);

        Assert.Matches("^([0-9A-HJKMNP-TV-Z]{4}-){7}[0-9A-HJKMNP-TV-Z]{4}$", text);
        Assert.Equal(code.Bytes.ToArray(), parsed.Bytes.ToArray());
    }

    [Fact]
    public void RecoveryCode_ParseErrorDoesNotRepeatTheInput()
    {
        var error = Assert.Throws<FormatException>(() => RecoveryCode.Parse("SYNTHETIC-MARKER-UUUU"));

        Assert.DoesNotContain("SYNTHETIC", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CredentialVerifier_RejectsAnotherSecretOrCredential()
    {
        var secret = RandomNumberGenerator.GetBytes(32);
        var id = Guid.NewGuid();
        var verifier = CredentialWraps.ComputeVerifier(secret, id);

        Assert.False(CredentialWraps.VerifierMatches(RandomNumberGenerator.GetBytes(32), id, verifier));
        Assert.False(CredentialWraps.VerifierMatches(secret, Guid.NewGuid(), verifier));
        Assert.False(CredentialWraps.VerifierMatches(secret[..16], id, verifier));
        Assert.Throws<ArgumentException>(() => CredentialWraps.ComputeVerifier(new byte[16], id));
    }

    [Fact]
    public void CredentialWrap_RefusesUnknownGroupsAndNonGroupKeys()
    {
        using var groupKey = GroupKeys.Create();
        using var identityKey = Key.Create(SignatureAlgorithm.Ed25519);
        var secret = RandomNumberGenerator.GetBytes(32);

        Assert.Throws<ArgumentException>(() => CredentialWraps.WrapGroupKey(groupKey, Header, secret, Guid.NewGuid(), "root", 1));
        Assert.Throws<ArgumentException>(() => CredentialWraps.WrapGroupKey(identityKey, Header, secret, Guid.NewGuid(), "vitals", 1));
    }

    [Fact]
    public void RootKey_SealsOnlyKeysThatFitTheSlot()
    {
        using var rootKey = RootKey.Create();
        using var groupKey = GroupKeys.Create();
        var slot = RootSealSlot.Group(Header.UserId, 1, "sleep", 1);

        var sealedKey = rootKey.SealPrivateKey(groupKey, slot);
        using var opened = rootKey.OpenPrivateKey(slot, sealedKey);

        Assert.Equal(GroupKeys.PublicKeyBytes(groupKey), GroupKeys.PublicKeyBytes(opened));
        Assert.Throws<ArgumentException>(() => rootKey.SealPrivateKey(groupKey, RootSealSlot.Identity(Header.UserId, 1)));
        Assert.Throws<ArgumentException>(() => RootSealSlot.Group(Header.UserId, 1, RootSealSlot.IdentityTarget, 0));
        Assert.Throws<CryptographicException>(() => rootKey.OpenPrivateKey(slot, sealedKey[..^1]));
    }

    [Fact]
    public void Pepper_RefusesBadIdsAndSizes()
    {
        Assert.Throws<ArgumentException>(() => Pepper.FromBytes("has space", new byte[32]));
        Assert.Throws<ArgumentException>(() => Pepper.FromBytes("p1", new byte[31]));
    }

    [Fact]
    public void KeyTypes_PrintNoKeyMaterial()
    {
        using var pepper = Pepper.Create("p1");
        using var rootKey = RootKey.Create();
        using var code = RecoveryCode.Create();
        object[] values =
        [
            pepper, rootKey, code, Header, new WrappedKey(null, [1], [2]), RootSealSlot.Identity(Header.UserId, 1),
            new DeviceSealContext(Header.UserId, Guid.NewGuid(), Guid.NewGuid()),
        ];

        foreach (var value in values)
        {
            Assert.Equal(value.GetType().Name, value.ToString());
        }
    }

    private static byte[] Export(RootKey rootKey)
    {
        var bytes = new byte[RootKey.Size];
        rootKey.Export(bytes);
        return bytes;
    }
}
