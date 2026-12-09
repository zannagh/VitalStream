// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Crypto.Tests;

/// <summary><c>test/vectors/vs1/history-retire.json</c>: the pinned phone's signed retirement of a group's old history.</summary>
public sealed class HistoryRetireVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/history-retire.json");

    [Fact]
    public void Accepted_IsThePublishedMessage_AndVerifies_WithinTheWindowOnly()
    {
        var entry = Assert.Single(Vectors.GetProperty("accepted").EnumerateArray().ToList());
        var (user, terms) = Fields(entry);
        Assert.Equal(entry.Hex("message"), HistoryRetireSignature.Message(user, terms));
        var at = DateTimeOffset.FromUnixTimeMilliseconds(terms.AtMs);
        Assert.True(HistoryRetireSignature.IsValid(entry.Hex("upload_public_key"), user, terms, entry.Hex("signature"), at));
        Assert.False(HistoryRetireSignature.IsValid(
            entry.Hex("upload_public_key"), user, terms, entry.Hex("signature"), at + HistoryRetireSignature.Window + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void TheVersionIsThree_TheFirstThePhoneSigns() =>
        Assert.Equal(3, HistoryRetireSignature.Version);

    [Fact]
    public void Refused_SignaturesForAnythingElse_DoNotVerify()
    {
        var entries = Vectors.GetProperty("refused").EnumerateArray().ToList();
        Assert.Equal(9, entries.Count);
        foreach (var entry in entries)
        {
            var (user, terms) = Fields(entry);
            Assert.False(
                HistoryRetireSignature.IsValid(entry.Hex("upload_public_key"), user, terms, entry.Hex("signature"), DateTimeOffset.FromUnixTimeMilliseconds(terms.AtMs)),
                entry.Text("name"));
        }
    }

    private static (Guid User, HistoryRetirementTerms Terms) Fields(JsonElement entry) =>
        (Guid.Parse(entry.Text("user_id")), new HistoryRetirementTerms(
            Guid.Parse(entry.Text("retirement_id")), entry.Text("group"), entry.GetProperty("group_epoch").GetInt64(),
            entry.GetProperty("key_epoch").GetInt64(), entry.GetProperty("count").GetInt64(), entry.GetProperty("high_water_seq").GetInt64(),
            entry.GetProperty("at_ms").GetInt64()));
}
