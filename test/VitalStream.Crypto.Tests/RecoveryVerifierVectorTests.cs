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

    [Fact]
    public void Proofs_AreThePublishedOnes_AndCheckOnlyForTheirManifest()
    {
        foreach (var entry in Vectors.GetProperty("proofs").EnumerateArray())
        {
            var (user, recovery) = (Guid.Parse(entry.Text("user_id")), Guid.Parse(entry.Text("recovery_id")));
            var verifier = RecoveryVerifier.Derive(entry.Hex("code"), user, recovery);
            Assert.Equal(entry.Hex("verifier"), verifier);
            Assert.Equal(entry.Hex("proof"), RecoveryVerifier.Proof(verifier, user, recovery, entry.Hex("manifest")));
            Assert.True(RecoveryVerifier.ProofMatches(verifier, user, recovery, entry.Hex("manifest"), entry.Hex("proof")));
            Assert.False(RecoveryVerifier.ProofMatches(verifier, user, recovery, [.. entry.Hex("manifest"), 0], entry.Hex("proof")));
        }
    }

    [Fact]
    public void RefusedProofs_MadeForAnotherAccountRecoveryOrChange4_DoNotMatch()
    {
        var entries = Vectors.GetProperty("refused_proofs").EnumerateArray().ToList();
        Assert.Equal(3, entries.Count);
        foreach (var entry in entries)
        {
            var (user, recovery) = (Guid.Parse(entry.Text("user_id")), Guid.Parse(entry.Text("recovery_id")));
            var verifier = RecoveryVerifier.Derive(entry.Hex("code"), user, recovery);
            Assert.False(RecoveryVerifier.ProofMatches(verifier, user, recovery, entry.Hex("manifest"), entry.Hex("proof")), entry.Text("name"));
        }
    }

    [Fact]
    public void PhoneChangeProofs_AreThePublishedOnes_MatchOnlyTheirHandoff_AndDifferFromARecoveryProof()
    {
        var entries = Vectors.GetProperty("phone_change_proofs").EnumerateArray().ToList();
        Assert.Equal(2, entries.Count);
        foreach (var entry in entries)
        {
            var (user, recovery, handoff) = (Guid.Parse(entry.Text("user_id")), Guid.Parse(entry.Text("recovery_id")), Guid.Parse(entry.Text("handoff_id")));
            var verifier = entry.Hex("verifier");
            Assert.Equal(entry.Hex("proof"), RecoveryVerifier.PhoneChangeProof(verifier, user, recovery, handoff, entry.Hex("manifest")));
            Assert.True(RecoveryVerifier.PhoneChangeProofMatches(verifier, user, recovery, handoff, entry.Hex("manifest"), entry.Hex("proof")));
            Assert.False(RecoveryVerifier.PhoneChangeProofMatches(verifier, user, recovery, Guid.NewGuid(), entry.Hex("manifest"), entry.Hex("proof")));
            Assert.False(RecoveryVerifier.ProofMatches(verifier, user, recovery, entry.Hex("manifest"), entry.Hex("proof")));
        }
    }
}
