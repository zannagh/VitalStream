// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text;
using System.Text.Json;
using VitalStream.Client.Crypto;
using VitalStream.Client.Records;

namespace VitalStream.Client.Tests;

public sealed class SamplePayloadVectorTests
{
    private static readonly JsonElement Vector = Vectors.Load("vs1/sample-payload.json");

    public static TheoryData<string> Cases() =>
        new(Vector.GetProperty("cases").EnumerateArray().Select(c => c.Text("name")));

    [Theory]
    [MemberData(nameof(Cases))]
    public void EachCase_OpensOrFails_AsTheVectorSays(string name)
    {
        var vector = Vector.GetProperty("cases").EnumerateArray().Single(c => c.Text("name") == name);
        var aad = vector.GetProperty("aad");
        var key = new OpenedDataKey(Guid.NewGuid(), Vector.GetProperty("context").Text("group"), Vector.Hex("data_key"), Vector.Hex("data_key_commit_tag"));
        var sealedPayload = vector.Hex("sealed");
        var record = new SealedRecord(
            "stored",
            1,
            Guid.Parse(aad.Text("sample_uuid")),
            aad.Text("type"),
            key.Group,
            long.Parse(aad.Text("start_us"), CultureInfo.InvariantCulture),
            long.Parse(aad.Text("end_us"), CultureInfo.InvariantCulture),
            Guid.Parse(aad.Text("source_id")),
            int.Parse(aad.Text("payload_version"), CultureInfo.InvariantCulture),
            key.Id,
            sealedPayload[..12],
            sealedPayload[12..]);

        var payload = SamplePayload.Open(key, Guid.Parse(aad.Text("user_id")), record);

        if (vector.Text("expect") == "ok")
        {
            Assert.Equal(vector.Text("payload_utf8"), Encoding.UTF8.GetString(Assert.IsType<byte[]>(payload)));
        }
        else
        {
            Assert.Null(payload);
        }
    }
}
