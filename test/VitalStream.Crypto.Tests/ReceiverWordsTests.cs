// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.Tests;

/// <summary><c>test/vectors/vs1/receiver-words.json</c>: a receiver key's eight words, which the clients print and the phone shows.</summary>
public sealed class ReceiverWordsTests
{
    [Fact]
    public void EveryKey_HasThePublishedFingerprintAndWords()
    {
        var keys = VectorFile.Load("vs1/receiver-words.json").GetProperty("keys").EnumerateArray().ToList();
        Assert.NotEmpty(keys);
        foreach (var key in keys)
        {
            var fingerprint = SigningKeys.Fingerprint(SigningKeys.ApiReceiverRole, key.Hex("public_key"));

            Assert.Equal(key.Hex("fingerprint"), fingerprint);
            Assert.Equal(key.GetProperty("words").EnumerateArray().Select(w => w.GetString()), FingerprintWords.For(fingerprint));
        }
    }
}
