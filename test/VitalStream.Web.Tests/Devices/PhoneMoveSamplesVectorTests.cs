// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using System.Text.Json.Nodes;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Web.Tests.Ui;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// <c>test/vectors/vs1/move-samples.json</c>: the server writes the test read's answer with exactly the vector's fields,
/// built from the shared data-key and sample-payload vectors the phone opens.
/// </summary>
public sealed class PhoneMoveSamplesVectorTests
{
    [Fact]
    public void Answer_IsTheVectorsJson()
    {
        var key = Load("data-key.json");
        var payload = Load("sample-payload.json");
        var ok = payload.GetProperty("cases").EnumerateArray().First(c => c.GetProperty("expect").GetString() == "ok");
        var aad = ok.GetProperty("aad");
        var sealedPayload = Hex(ok.GetProperty("sealed"));
        var context = key.GetProperty("context");
        var group = context.GetProperty("group").GetString()!;
        var epoch = int.Parse(context.GetProperty("group_epoch").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        var record = new PhoneMoveTestRecord(
            Guid.Parse(aad.GetProperty("sample_uuid").GetString()!),
            aad.GetProperty("type").GetString()!,
            group,
            epoch,
            Number(aad, "start_us"),
            Number(aad, "end_us"),
            Guid.Parse(aad.GetProperty("source_id").GetString()!),
            (int)Number(aad, "payload_version"),
            sealedPayload[..12],
            sealedPayload[12..],
            Hex(key.GetProperty("enc")),
            Hex(key.GetProperty("wrapped_key")),
            Hex(key.GetProperty("commit_tag")));
        var answer = new PhoneMoveTestAnswer([new PhoneMoveTestEpoch(group, epoch)], [record]);

        var written = JsonSerializer.SerializeToNode(answer, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Load("move-samples.json").GetProperty("answer").GetRawText()), written));
    }

    private static JsonElement Load(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root(), "test", "vectors", "vs1", name))).RootElement;

    private static byte[] Hex(JsonElement element) => Convert.FromHexString(element.GetString()!);

    private static long Number(JsonElement element, string name) =>
        long.Parse(element.GetProperty(name).GetString()!, System.Globalization.CultureInfo.InvariantCulture);
}
