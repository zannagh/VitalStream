// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Crypto.Tests;

/// <summary><c>test/vectors/vs1/manifest-segments.json</c>, shared with the Swift client: the server splits a request as the phone splits its waiting list.</summary>
public sealed class PhoneManifestSegmentsVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/manifest-segments.json");

    [Fact]
    public void EveryCase_SplitsAsPublished()
    {
        var cases = Vectors.GetProperty("cases").EnumerateArray().ToList();
        Assert.Equal(11, cases.Count);

        foreach (var entry in cases)
        {
            var changes = entry.GetProperty("changes").EnumerateArray().Select(c => c.GetInt64()).ToList();
            var expected = entry.GetProperty("segments").EnumerateArray()
                .Select(s => string.Join(',', s.EnumerateArray().Select(i => i.GetInt32()))).ToList();

            var split = PhoneManifestSegments.Split([.. Enumerable.Range(0, changes.Count)], i => changes[i] == (long)KeyChange.TimeCorrection);

            Assert.True(expected.SequenceEqual(split.Select(s => string.Join(',', s))), entry.Text("name"));
        }
    }
}
