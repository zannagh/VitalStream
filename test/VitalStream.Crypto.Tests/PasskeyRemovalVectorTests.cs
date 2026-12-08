// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Crypto.Tests;

/// <summary>The pinned phone's signed removal of a passkey, against the published vectors; and only within the window.</summary>
public sealed class PasskeyRemovalVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/passkey-removal.json");

    [Fact]
    public void Accepted_IsThePublishedMessage_AndVerifies_WithinTheWindowOnly()
    {
        var entry = Assert.Single(Vectors.GetProperty("accepted").EnumerateArray().ToList());
        var (user, passkey, atMs) = (Guid.Parse(entry.Text("user_id")), Guid.Parse(entry.Text("passkey_id")), entry.GetProperty("at_ms").GetInt64());
        Assert.Equal(entry.Hex("message"), PasskeyRemovalSignature.Message(user, passkey, atMs));
        var at = DateTimeOffset.FromUnixTimeMilliseconds(atMs);
        Assert.True(PasskeyRemovalSignature.IsValid(entry.Hex("upload_public_key"), user, passkey, atMs, entry.Hex("signature"), at));
        Assert.False(PasskeyRemovalSignature.IsValid(
            entry.Hex("upload_public_key"), user, passkey, atMs, entry.Hex("signature"), at + PasskeyRemovalSignature.Window + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Refused_SignaturesForAnythingElse_DoNotVerify()
    {
        var entries = Vectors.GetProperty("refused").EnumerateArray().ToList();
        Assert.Equal(4, entries.Count);
        foreach (var entry in entries)
        {
            var (user, passkey, atMs) = (Guid.Parse(entry.Text("user_id")), Guid.Parse(entry.Text("passkey_id")), entry.GetProperty("at_ms").GetInt64());
            Assert.False(
                PasskeyRemovalSignature.IsValid(
                    entry.Hex("upload_public_key"), user, passkey, atMs, entry.Hex("signature"), DateTimeOffset.FromUnixTimeMilliseconds(atMs)),
                entry.Text("name"));
        }
    }
}
