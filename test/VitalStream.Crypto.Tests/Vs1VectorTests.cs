// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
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
    private static readonly JsonElement DataKeyVector = VectorFile.Load("vs1/data-key.json");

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
    public void SamplePayloadCases_SealOpenOrFailAsPublished()
    {
        using var dataKey = DataKey.FromBytes(Sample.Hex("data_key"), ReadContext(Sample.GetProperty("context")));
        Assert.Equal(Sample.Hex("data_key_commit_tag"), dataKey.CommitTag.ToArray());

        foreach (var testCase in Sample.GetProperty("cases").EnumerateArray())
        {
            var aad = ReadSampleAad(testCase.GetProperty("aad"));
            var sealedBox = testCase.Hex("sealed");
            if (testCase.Text("expect") == "fail")
            {
                Assert.Throws<CryptographicException>(() => SamplePayloadCipher.Open(dataKey, aad, sealedBox));
                continue;
            }

            var payload = System.Text.Encoding.UTF8.GetBytes(testCase.Text("payload_utf8"));
            Assert.Equal(testCase.Hex("aad_encoded"), aad.ToBytes(dataKey.Context.Group, dataKey.CommitTag));
            Assert.Equal(sealedBox, SamplePayloadCipher.Seal(dataKey, aad, payload, testCase.Hex("nonce")));
            Assert.Equal(payload, SamplePayloadCipher.Open(dataKey, aad, sealedBox));
        }
    }

    [Fact]
    public void DataKey_SealsAsPublished()
    {
        var context = ReadContext(DataKeyVector.GetProperty("context"));
        using var groupKey = ImportX25519(DataKeyVector.Hex("group_private_key"));
        using var ephemeral = ImportX25519(DataKeyVector.Hex("ephemeral_private_key"));

        var sealedKey = DataKeySealer.Seal(groupKey.PublicKey, context, DataKeyVector.Hex("data_key"), ephemeral);

        Assert.Equal(DataKeyVector.Hex("group_public_key"), groupKey.PublicKey.Export(KeyBlobFormat.RawPublicKey));
        Assert.Equal(DataKeyVector.Hex("info"), context.ToHpkeInfo());
        Assert.Equal(DataKeyVector.Hex("enc"), sealedKey.EncapsulatedKey);
        Assert.Equal(DataKeyVector.Hex("wrapped_key"), sealedKey.WrappedKey);
        Assert.Equal(DataKeyVector.Hex("commit_tag"), sealedKey.CommitTag);
    }

    [Fact]
    public void DataKey_OpensAndDecryptsThePublishedSample()
    {
        var context = ReadContext(DataKeyVector.GetProperty("context"));
        var sealedKey = new SealedDataKey(DataKeyVector.Hex("enc"), DataKeyVector.Hex("wrapped_key"), DataKeyVector.Hex("commit_tag"));
        using var groupKey = ImportX25519(DataKeyVector.Hex("group_private_key"));

        var first = Sample.GetProperty("cases")[0];

        using var dataKey = DataKeySealer.Open(groupKey, context, sealedKey);
        var payload = SamplePayloadCipher.Open(dataKey, ReadSampleAad(first.GetProperty("aad")), first.Hex("sealed"));

        Assert.Equal(first.Text("payload_utf8"), System.Text.Encoding.UTF8.GetString(payload));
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
        Guid.Parse(aad.Text("source_id")),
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
