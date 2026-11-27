// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using NSec.Cryptography;
using VitalStream.Crypto.Devices;
using VitalStream.Crypto.Hpke;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Crypto.Tests;

/// <summary>The key-wrap vectors under <c>test/vectors/vs1/wraps.json</c>, shared with the Swift client.</summary>
public sealed class WrapVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/wraps.json");

    public static TheoryData<string, string> MustFailCases()
    {
        var data = new TheoryData<string, string>();
        foreach (var testCase in Vectors.GetProperty("must_fail").EnumerateArray())
        {
            data.Add(testCase.Text("wrap"), testCase.Text("name"));
        }

        return data;
    }

    [Fact]
    public void Argon2id_MatchesPublished()
    {
        foreach (var testCase in Vectors.GetProperty("argon2id").EnumerateArray())
        {
            var input = new WrapVectorInputs(testCase);
            var output = new byte[32];

            KekDerivation.Argon2id(input.Text("passphrase"), input.Hex("salt"), input.Kdf(), output);

            Assert.Equal(input.Hex("output"), output);
        }
    }

    [Fact]
    public void PassphraseWrap_SealsAndOpensAsPublished()
    {
        var input = new WrapVectorInputs(Vectors.GetProperty("passphrase_wrap"));
        using var pepper = input.Pepper();
        using var rootKey = RootKey.FromBytes(input.Hex("root_key"));

        var wrapped = RootKeyWraps.WrapWithPassphrase(rootKey, input.Header, input.Text("passphrase"), pepper, input.Kdf(), input.Hex("salt"), input.Hex("nonce"));
        using var opened = RootKeyWraps.UnwrapWithPassphrase(input.Header, input.Text("passphrase"), input.Kdf(), pepper, wrapped);

        Assert.Equal(input.Hex("aad"), RootKeyWraps.PassphraseAad(input.Header, input.Kdf(), pepper));
        Assert.Equal(input.Hex("ciphertext"), wrapped.Ciphertext);
        Assert.Equal(input.Hex("root_key"), Export(opened));
    }

    [Fact]
    public void RecoveryWrap_SealsAndOpensAsPublished()
    {
        var input = new WrapVectorInputs(Vectors.GetProperty("recovery_wrap"));
        using var code = RecoveryCode.FromBytes(input.Hex("code"));
        using var rootKey = RootKey.FromBytes(input.Hex("root_key"));

        var wrapped = RootKeyWraps.WrapWithRecoveryCode(rootKey, input.Header, code, input.Hex("nonce"));
        using var opened = RootKeyWraps.UnwrapWithRecoveryCode(input.Header, code, wrapped);

        Assert.Equal(input.Text("code_text"), code.Format());
        Assert.Equal(input.Hex("aad"), RootKeyWraps.RecoveryAad(input.Header));
        Assert.Equal(input.Hex("ciphertext"), wrapped.Ciphertext);
        Assert.Equal(input.Hex("root_key"), Export(opened));
    }

    [Fact]
    public void RecoveryCodeParsing_AcceptsAndRejectsAsPublished()
    {
        foreach (var testCase in Vectors.GetProperty("recovery_parse").EnumerateArray())
        {
            var text = testCase.Text("text");
            if (testCase.GetProperty("code").ValueKind == JsonValueKind.Null)
            {
                Assert.Throws<FormatException>(() => RecoveryCode.Parse(text));
                continue;
            }

            using var code = RecoveryCode.Parse(text);
            Assert.Equal(testCase.Hex("code"), code.Bytes.ToArray());
        }
    }

    [Fact]
    public void CredentialWrap_SealsAndOpensAsPublished_AndItsVerifierDiffersFromTheKek()
    {
        var input = new WrapVectorInputs(Vectors.GetProperty("credential_wrap"));
        var secret = input.Hex("secret");
        var credentialId = input.Guid("credential_id");
        var kek = new byte[32];
        KekDerivation.FromCredential(secret, credentialId, kek, Vs1Suite.CredentialKeyLabel);
        using var groupKey = Key.Import(KeyAgreementAlgorithm.X25519, input.Hex("group_private_key"), KeyBlobFormat.RawPrivateKey, new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport });

        var wrapped = CredentialWraps.WrapGroupKey(groupKey, input.Header, secret, credentialId, input.Text("group"), input.Long("group_epoch"), input.Hex("nonce"));
        using var opened = CredentialWraps.UnwrapGroupKey(input.Header, secret, credentialId, input.Text("group"), input.Long("group_epoch"), wrapped);

        Assert.Equal(input.Hex("kek"), kek);
        Assert.Equal(input.Hex("verifier"), CredentialWraps.ComputeVerifier(secret, credentialId));
        Assert.NotEqual(kek, CredentialWraps.ComputeVerifier(secret, credentialId));
        Assert.True(CredentialWraps.VerifierMatches(secret, credentialId, input.Hex("verifier")));
        Assert.Equal(input.Hex("aad"), CredentialWraps.Aad(input.Header, input.Text("group"), input.Long("group_epoch")));
        Assert.Equal(input.Hex("ciphertext"), wrapped.Ciphertext);
        Assert.Equal(input.Hex("group_public_key"), opened.PublicKey.Export(KeyBlobFormat.RawPublicKey));
    }

    [Fact]
    public void RootSeals_SealAndOpenAsPublished()
    {
        foreach (var testCase in Vectors.GetProperty("root_seals").EnumerateArray())
        {
            var input = new WrapVectorInputs(testCase);
            using var rootKey = RootKey.FromBytes(input.Hex("root_key"));
            using var opened = rootKey.OpenPrivateKey(input.Slot(), input.Hex("sealed"));

            var sealedKey = rootKey.SealPrivateKey(opened, input.Slot(), input.Hex("sealed")[..24]);

            Assert.Equal(input.Hex("aad"), input.Slot().ToAad());
            Assert.Equal(input.Hex("sealed"), sealedKey);
            Assert.Equal(input.Hex("private_key"), opened.Export(KeyBlobFormat.RawPrivateKey));
        }

        var identity = new WrapVectorInputs(Vectors.GetProperty("root_seals")[0]);
        using var identityKey = Key.Import(SignatureAlgorithm.Ed25519, identity.Hex("private_key"), KeyBlobFormat.RawPrivateKey);
        Assert.Equal(identity.Hex("public_key"), identityKey.PublicKey.Export(KeyBlobFormat.RawPublicKey));
    }

    [Fact]
    public void DeviceSeal_SealsAndOpensAsPublished()
    {
        var input = new WrapVectorInputs(Vectors.GetProperty("device_seal"));
        var context = new DeviceSealContext(input.Guid("user_id"), input.Guid("device_id"), input.Guid("item_id"));
        using var deviceKey = Key.Import(KeyAgreementAlgorithm.X25519, input.Hex("device_private_key"), KeyBlobFormat.RawPrivateKey);
        using var ephemeral = Key.Import(KeyAgreementAlgorithm.X25519, input.Hex("ephemeral_private_key"), KeyBlobFormat.RawPrivateKey);
        var payload = System.Text.Encoding.UTF8.GetBytes(input.Text("payload_utf8"));

        var sealedPayload = DeviceSeal.Seal(deviceKey.PublicKey, context, payload, ephemeral);

        Assert.Equal(input.Hex("info"), context.ToHpkeInfo());
        Assert.Equal(input.Hex("enc"), sealedPayload.EncapsulatedKey);
        Assert.Equal(input.Hex("ciphertext"), sealedPayload.Ciphertext);
        Assert.Equal(payload, DeviceSeal.Open(deviceKey, context, sealedPayload));
        Assert.Throws<CryptographicException>(() => DeviceSeal.Open(deviceKey, context with { ItemId = Guid.Empty }, sealedPayload));
        Assert.Throws<CryptographicException>(() => DeviceSeal.Open(deviceKey, context, new HpkeSealed(sealedPayload.EncapsulatedKey, sealedPayload.Ciphertext[..^1])));
    }

    [Theory]
    [MemberData(nameof(MustFailCases))]
    public void MustFailCases_DoNotOpen(string wrap, string name)
    {
        var testCase = Vectors.GetProperty("must_fail").EnumerateArray().Single(c => c.Text("wrap") == wrap && c.Text("name") == name);
        var baseName = wrap switch
        {
            "identity_seal" or "group_seal" => null,
            "device" => "device_seal",
            "passphrase_as_recovery" => "passphrase_wrap",
            _ => wrap + "_wrap",
        };
        var source = baseName is null ? Vectors.GetProperty("root_seals")[wrap == "identity_seal" ? 0 : 1] : Vectors.GetProperty(baseName);
        var input = new WrapVectorInputs(source, testCase.GetProperty("change"));

        Assert.ThrowsAny<CryptographicException>(() => input.Open(wrap));
    }

    private static byte[] Export(RootKey rootKey)
    {
        var bytes = new byte[RootKey.Size];
        rootKey.Export(bytes);
        return bytes;
    }
}
