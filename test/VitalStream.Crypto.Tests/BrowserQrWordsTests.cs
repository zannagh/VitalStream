// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.Tests;

/// <summary>The browser key's eight words in <c>test/vectors/vs1/browser-qr.json</c>, which the phone shows too.</summary>
public sealed class BrowserQrWordsTests
{
    [Fact]
    public void EveryAcceptedKey_HasThePublishedFingerprintAndWords()
    {
        var entries = VectorFile.Load("vs1/browser-qr.json").GetProperty("accepted").EnumerateArray().ToList();
        Assert.NotEmpty(entries);
        foreach (var entry in entries)
        {
            var fingerprint = SigningKeys.Fingerprint(SigningKeys.BrowserReaderRole, entry.Hex("key"));

            Assert.Equal(entry.Hex("fingerprint"), fingerprint);
            Assert.Equal(entry.GetProperty("words").EnumerateArray().Select(w => w.GetString()), FingerprintWords.For(fingerprint));
        }
    }
}
