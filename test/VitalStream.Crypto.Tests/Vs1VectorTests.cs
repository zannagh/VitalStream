// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using NSec.Cryptography;
using VitalStream.Crypto.DataKeys;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Payload;

namespace VitalStream.Crypto.Tests;

/// <summary>The VS1 vectors under <c>test/vectors/vs1</c>, shared with the Swift client.</summary>
public sealed class Vs1VectorTests
{
    private static readonly JsonElement Canon = VectorFile.Load("vs1/canon.json");
    private static readonly JsonElement Sample = VectorFile.Load("vs1/sample-payload.json");
    private static readonly JsonElement DataKey = VectorFile.Load("vs1/data-key.json");

    [Fact]
    public void CanonCases_EncodeAsPublished()
    {
        foreach (var testCase in Canon.GetProperty("cases").EnumerateArray())
        {
            var writer = new CanonicalWriter();
            foreach (var field in testCase.GetProperty("fields").EnumerateArray())
            {
                AddField(writer, field.EnumerateObject().Single());
            }

            Assert.Equal(testCase.Text("encoded"), Convert.ToHexStringLower(writer.ToArray()));
        }
    }

    [Fact]
    public void SamplePayload_SealsAndOpensAsPublished()
    {
        var aad = ReadSampleAad(Sample.GetProperty("aad"));
        using var dataKey = Key.Import(AeadAlgorithm.ChaCha20Poly1305, Sample.Hex("data_key"), KeyBlobFormat.RawSymmetricKey);
        var payload = System.Text.Encoding.UTF8.GetBytes(Sample.Text("payload_utf8"));

        Assert.Equal(Sample.Hex("aad_encoded"), aad.ToBytes());
        Assert.Equal(Sample.Hex("sealed"), SamplePayloadCipher.Seal(dataKey, aad, payload, Sample.Hex("nonce")));
        Assert.Equal(payload, SamplePayloadCipher.Open(dataKey, aad, Sample.Hex("sealed")));
    }

    [Fact]
    public void DataKey_SealsAsPublished()
    {
        var context = ReadContext(DataKey.GetProperty("context"));
        using var groupKey = ImportX25519(DataKey.Hex("group_private_key"));
        using var ephemeral = ImportX25519(DataKey.Hex("ephemeral_private_key"));

        var sealedKey = DataKeySealer.Seal(groupKey.PublicKey, context, DataKey.Hex("data_key"), ephemeral);

        Assert.Equal(DataKey.Hex("group_public_key"), groupKey.PublicKey.Export(KeyBlobFormat.RawPublicKey));
        Assert.Equal(DataKey.Hex("info"), context.ToHpkeInfo());
        Assert.Equal(DataKey.Hex("enc"), sealedKey.EncapsulatedKey);
        Assert.Equal(DataKey.Hex("wrapped_key"), sealedKey.WrappedKey);
        Assert.Equal(DataKey.Hex("commit_tag"), sealedKey.CommitTag);
    }

    [Fact]
    public void DataKey_OpensAndDecryptsThePublishedSample()
    {
        var context = ReadContext(DataKey.GetProperty("context"));
        var sealedKey = new SealedDataKey(DataKey.Hex("enc"), DataKey.Hex("wrapped_key"), DataKey.Hex("commit_tag"));
        using var groupKey = ImportX25519(DataKey.Hex("group_private_key"));

        using var dataKey = DataKeySealer.Open(groupKey, context, sealedKey);
        var payload = SamplePayloadCipher.Open(dataKey, ReadSampleAad(Sample.GetProperty("aad")), Sample.Hex("sealed"));

        Assert.Equal(Sample.Text("payload_utf8"), System.Text.Encoding.UTF8.GetString(payload));
    }

    private static void AddField(CanonicalWriter writer, JsonProperty field)
    {
        var value = field.Value.GetString()!;
        _ = field.Name switch
        {
            "utf8" => writer.Add(value),
            "uuid" => writer.Add(Guid.Parse(value)),
            "int64" => writer.Add(long.Parse(value, System.Globalization.CultureInfo.InvariantCulture)),
            "hex" => writer.Add(Convert.FromHexString(value)),
            _ => throw new InvalidDataException("Unknown canon field type " + field.Name),
        };
    }

    private static SampleAad ReadSampleAad(JsonElement aad) => new(
        Guid.Parse(aad.Text("user_id")),
        Guid.Parse(aad.Text("sample_uuid")),
        aad.Text("type"),
        ReadInt64(aad, "start_us"),
        ReadInt64(aad, "end_us"),
        aad.Text("source_id"),
        (int)ReadInt64(aad, "payload_version"));

    private static DataKeyContext ReadContext(JsonElement context) => new(
        Guid.Parse(context.Text("user_id")),
        context.Text("group"),
        ReadInt64(context, "group_epoch"));

    private static long ReadInt64(JsonElement element, string name) =>
        long.Parse(element.Text(name), System.Globalization.CultureInfo.InvariantCulture);

    private static Key ImportX25519(byte[] privateKey) =>
        Key.Import(KeyAgreementAlgorithm.X25519, privateKey, KeyBlobFormat.RawPrivateKey);
}
