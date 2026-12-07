// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Records;

namespace VitalStream.Client.Tests;

/// <summary><c>vs1/receiver-words.json</c>: a receiver key prints the eight words the phone shows for it.</summary>
public sealed class ReceiverWordsVectorTests
{
    [Fact]
    public void EveryKey_PrintsThePublishedWords()
    {
        var keys = Vectors.Load("vs1/receiver-words.json").GetProperty("keys").EnumerateArray().ToList();
        Assert.NotEmpty(keys);
        foreach (var entry in keys)
        {
            var key = ReceiverKey.Parse(Convert.ToBase64String(Convert.FromHexString(entry.Text("private_key"))));

            Assert.Equal(Convert.ToBase64String(Convert.FromHexString(entry.Text("public_key"))), key.PublicKey);
            Assert.Equal(entry.GetProperty("words").EnumerateArray().Select(w => w.GetString()), key.Words);
        }
    }
}
