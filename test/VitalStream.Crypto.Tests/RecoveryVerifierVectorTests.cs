// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Crypto.Tests;

/// <summary><c>test/vectors/vs1/recovery-verifier.json</c>, shared with the phone.</summary>
public sealed class RecoveryVerifierVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/recovery-verifier.json");

    [Fact]
    public void Accepted_GiveThePublishedVerifiers_EachItsOwn()
    {
        var entries = Vectors.GetProperty("accepted").EnumerateArray().ToList();

        foreach (var entry in entries)
        {
            var (user, recovery) = (Guid.Parse(entry.Text("user_id")), Guid.Parse(entry.Text("recovery_id")));
            Assert.Equal(entry.Hex("verifier"), RecoveryVerifier.Derive(entry.Hex("code"), user, recovery));
            Assert.True(RecoveryVerifier.Matches(entry.Hex("code"), user, recovery, entry.Hex("verifier")));
        }

        Assert.Equal(entries.Count, entries.Select(e => e.Text("verifier")).Distinct().Count());
        var first = entries[0];
        Assert.False(RecoveryVerifier.Matches(
            first.Hex("code"),
            Guid.Parse(first.Text("user_id")),
            Guid.NewGuid(),
            first.Hex("verifier")));
    }

    [Fact]
    public void Refused_CodesOfAnotherLength()
    {
        foreach (var entry in Vectors.GetProperty("refused").EnumerateArray())
        {
            var (user, recovery) = (Guid.Parse(entry.Text("user_id")), Guid.Parse(entry.Text("recovery_id")));
            Assert.Throws<ArgumentException>(() => RecoveryVerifier.Derive(entry.Hex("code"), user, recovery));
            Assert.False(RecoveryVerifier.Matches(entry.Hex("code"), user, recovery, new byte[32]));
        }
    }
}
