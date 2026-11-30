// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.Tests;

public sealed class FingerprintWordsTests
{
    private static readonly JsonElement Vector = VectorFile.Load("vs1/fingerprint-words.json");

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Vector_WordsMatch(int index)
    {
        var data = Vector.GetProperty("cases")[index];
        var expected = data.GetProperty("words").EnumerateArray().Select(w => w.GetString()!);

        Assert.Equal(expected, FingerprintWords.For(data.Hex("fingerprint")));
    }

    [Theory]
    [InlineData(31)]
    [InlineData(33)]
    public void For_RefusesOtherLengths(int length)
    {
        Assert.Throws<ArgumentException>(() => FingerprintWords.For(new byte[length]));
    }
}
