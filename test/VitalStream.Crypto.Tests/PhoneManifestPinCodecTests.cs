// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using VitalStream.Crypto.PhoneKeys;
using static VitalStream.Crypto.Tests.PhoneManifestVectorReader;

namespace VitalStream.Crypto.Tests;

/// <summary><c>test/vectors/vs1/phone-pin.json</c>, shared with the Swift client, and every pin of the manifest vectors.</summary>
public sealed class PhoneManifestPinCodecTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/phone-pin.json");

    public static TheoryData<string> RefusedNames()
    {
        var data = new TheoryData<string>();
        foreach (var entry in Vectors.GetProperty("refused").EnumerateArray())
        {
            data.Add(entry.Text("name"));
        }

        return data;
    }

    [Fact]
    public void Accepted_EncodeAndDecodeAsPublished()
    {
        var entries = Vectors.GetProperty("accepted").EnumerateArray().ToList();
        Assert.Equal(2, entries.Count);

        foreach (var entry in entries)
        {
            var pin = Pin(entry);

            Assert.Equal(entry.Hex("encoded"), PhoneManifestPinCodec.Encode(pin));
            AssertSame(pin, PhoneManifestPinCodec.Decode(entry.Hex("encoded")));
        }
    }

    [Theory]
    [MemberData(nameof(RefusedNames))]
    public void Refused_AreNotDecoded(string name)
    {
        var entry = Vectors.GetProperty("refused").EnumerateArray().Single(e => e.Text("name") == name);

        Assert.Throws<CryptographicException>(() => PhoneManifestPinCodec.Decode(entry.Hex("encoded")));
    }

    [Fact]
    public void EveryPinOfTheManifestVectors_SurvivesTheRoundTrip()
    {
        var pins = new List<JsonElement>();
        foreach (var file in new[] { "vs1/phone-manifest.json", "vs1/time-correction.json" })
        {
            Collect(VectorFile.Load(file), pins);
        }

        Assert.NotEmpty(pins);
        foreach (var json in pins)
        {
            var pin = Pin(json);
            var encoded = PhoneManifestPinCodec.Encode(pin);

            AssertSame(pin, PhoneManifestPinCodec.Decode(encoded));
            Assert.Equal(encoded, PhoneManifestPinCodec.Encode(PhoneManifestPinCodec.Decode(encoded)));
        }
    }

    // Every object under a "pin" or "next_pin" key, anywhere in the file.
    private static void Collect(JsonElement element, List<JsonElement> pins)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                Collect(item, pins);
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name is "pin" or "next_pin" && property.Value.ValueKind == JsonValueKind.Object)
                {
                    pins.Add(property.Value);
                }

                Collect(property.Value, pins);
            }
        }
    }
}
