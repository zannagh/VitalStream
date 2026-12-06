// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;
using VitalStream.Crypto.ReaderGrants;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Crypto.Tests;

/// <summary><c>test/vectors/vs1/reader-auth.json</c>, shared with the TypeScript reader.</summary>
public sealed class ReaderAuthVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/reader-auth.json");

    private static readonly Guid UserId = Guid.Parse(Vectors.Text("user_id"));

    private static readonly Guid RequestId = Guid.Parse(Vectors.Text("request_id"));

    [Fact]
    public void Key_IsDerivedAsPublished_AndBoundToTheRequest()
    {
        Assert.Equal(Vectors.Hex("key"), ReaderAuthKey.Derive(Vectors.Hex("secret"), UserId, RequestId));
        Assert.Equal(Vectors.Hex("other_request_key"), ReaderAuthKey.Derive(Vectors.Hex("secret"), UserId, Guid.Parse("00000000-0000-4000-8000-0000000000c2")));
    }

    [Fact]
    public void Requests_HaveThePublishedMessageAndMac_AndOnlyThatMacVerifies()
    {
        var key = Vectors.Hex("key");
        foreach (var entry in Vectors.GetProperty("requests").EnumerateArray())
        {
            var message = ReaderAuthKey.Message(
                entry.Text("method"), entry.Text("path_and_query"), Guid.Parse(entry.Text("grant_id")), long.Parse(entry.Text("time_ms"), CultureInfo.InvariantCulture));
            var mac = entry.Hex("mac");

            Assert.Equal(entry.Hex("message"), message);
            Assert.Equal(mac, ReaderAuthKey.Mac(key, message));
            Assert.True(ReaderAuthKey.Verify(key, message, mac), entry.Text("name"));
            mac[0] ^= 1;
            Assert.False(ReaderAuthKey.Verify(key, message, mac), entry.Text("name"));
            Assert.False(ReaderAuthKey.Verify(key, message, mac[..^1]), entry.Text("name"));
        }
    }

    [Fact]
    public void Refused_DoNotVerify()
    {
        var key = Vectors.Hex("key");
        var entries = Vectors.GetProperty("refused").EnumerateArray().ToList();
        Assert.NotEmpty(entries);
        foreach (var entry in entries)
        {
            var message = ReaderAuthKey.Message(
                entry.Text("method"), entry.Text("path_and_query"), Guid.Parse(entry.Text("grant_id")), long.Parse(entry.Text("time_ms"), CultureInfo.InvariantCulture));

            Assert.False(ReaderAuthKey.Verify(key, message, entry.Hex("mac")), entry.Text("name"));
        }
    }

    [Fact]
    public void SealedKey_OpensOnlyForItsAccountAndRequest()
    {
        using var pepper = Pepper.Create("test");
        var key = Vectors.Hex("key");
        var sealedKey = ReaderAuthKey.Seal(pepper, UserId, RequestId, key);

        Assert.Equal(key, ReaderAuthKey.TryOpen(pepper, UserId, RequestId, sealedKey));
        Assert.Null(ReaderAuthKey.TryOpen(pepper, Guid.NewGuid(), RequestId, sealedKey));
        Assert.Null(ReaderAuthKey.TryOpen(pepper, UserId, Guid.NewGuid(), sealedKey));
        Assert.Null(ReaderAuthKey.TryOpen(pepper, UserId, RequestId, sealedKey[..^1]));
        Assert.Null(ReaderAuthKey.TryOpen(pepper, UserId, RequestId, null));
    }
}
