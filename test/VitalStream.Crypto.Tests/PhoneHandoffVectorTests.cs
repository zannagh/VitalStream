// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Crypto.Tests;

/// <summary>The pinned phone's signed handoff of its keys, against the published vectors.</summary>
public sealed class PhoneHandoffVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/phone-handoff.json");

    [Fact]
    public void Accepted_IsThePublishedMessage_AndVerifies()
    {
        var entry = Assert.Single(Vectors.GetProperty("accepted").EnumerateArray().ToList());
        Assert.Equal(entry.Hex("message"), Message(entry));
        Assert.True(IsValid(entry));
    }

    [Fact]
    public void Refused_SignaturesForAnythingElse_DoNotVerify()
    {
        var entries = Vectors.GetProperty("refused").EnumerateArray().ToList();
        Assert.Equal(5, entries.Count);
        Assert.All(entries, entry => Assert.False(IsValid(entry), entry.Text("name")));
    }

    private static byte[] Message(JsonElement entry) => PhoneHandoffSignature.Message(
        Guid.Parse(entry.Text("user_id")), Guid.Parse(entry.Text("handoff_id")), Guid.Parse(entry.Text("to_device_id")),
        entry.Hex("to_upload_key"), entry.Hex("enc"), entry.Hex("ciphertext"), entry.GetProperty("at_ms").GetInt64());

    private static bool IsValid(JsonElement entry)
    {
        var atMs = entry.GetProperty("at_ms").GetInt64();
        return PhoneHandoffSignature.IsValid(
            entry.Hex("upload_public_key"), Guid.Parse(entry.Text("user_id")), Guid.Parse(entry.Text("handoff_id")),
            Guid.Parse(entry.Text("to_device_id")), entry.Hex("to_upload_key"), entry.Hex("enc"), entry.Hex("ciphertext"), atMs,
            entry.Hex("signature"), DateTimeOffset.FromUnixTimeMilliseconds(atMs));
    }
}
