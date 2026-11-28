// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using VitalStream.Authentication.Passphrases;

namespace VitalStream.Web.Tests.Accounts;

public sealed class PassphraseTests
{
    /// <summary>SHA-256 of https://www.eff.org/files/2016/07/18/eff_large_wordlist.txt as EFF publishes it.</summary>
    private const string EffListSha256 = "addd35536511597a02fa0a9ff1e5284677b8883b83e986e43f15a3db996b903e";

    [Fact]
    public void Wordlist_IsEffsLargeList_InItsPublishedOrder()
    {
        var file = new StringBuilder();
        for (var i = 0; i < Diceware.Words.Count; i++)
        {
            var dice = string.Concat(Enumerable.Range(0, 5).Select(d => (char)('1' + (i / (int)Math.Pow(6, 4 - d) % 6))));
            file.Append(dice).Append('\t').Append(Diceware.Words[i]).Append('\n');
        }

        Assert.Equal(EffListSha256, Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(file.ToString()))));
    }

    [Fact]
    public void Generate_GivesSixListedWords_AndDifferentPhrases()
    {
        var phrases = Enumerable.Range(0, 20).Select(_ => Diceware.Generate()).ToList();

        Assert.All(phrases, p => Assert.All(p.Split(' '), w => Assert.Contains(w, Diceware.Words)));
        Assert.All(phrases, p => Assert.Equal(Diceware.WordCount, p.Split(' ').Length));
        Assert.Equal(phrases.Count, phrases.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("password123")]
    [InlineData("Correct Horse")]
    [InlineData("SyntheticMember1")]
    [InlineData("qwertyuiopasdfgh")]
    public void Policy_RefusesGuessablePassphrases(string passphrase)
    {
        Assert.False(PassphrasePolicy.IsStrongEnough(passphrase, "Synthetic Member"));
    }

    [Fact]
    public void Policy_AcceptsAStrongPassphrase_AndRefusesMalformedOrOverlongInput()
    {
        Assert.True(PassphrasePolicy.IsStrongEnough("vq8 Lantern-orbit 3 fizzled ##mauve", "Synthetic Member"));
        Assert.False(PassphrasePolicy.IsStrongEnough(new string('x', PassphrasePolicy.MaxLength + 1), "Synthetic Member"));
        Assert.False(PassphrasePolicy.IsWellFormed("vq8 Lantern-orbit\n3 fizzled ##mauve"));
        Assert.False(PassphrasePolicy.IsWellFormed("vq8 Lantern-orbit 3 fizzled " + (char)0xD800));
        Assert.False(PassphrasePolicy.IsWellFormed(string.Empty));
    }

    [Fact]
    public void Offers_AcceptOnlyTheExactPhrase_ForTheAccountItWasOfferedTo()
    {
        using var offers = new PassphraseOffers();
        var userId = Guid.NewGuid();
        var (passphrase, token) = offers.Offer(userId);

        Assert.True(offers.WasOffered(userId, passphrase, token));
        Assert.False(offers.WasOffered(Guid.NewGuid(), passphrase, token));
        Assert.False(offers.WasOffered(userId, passphrase + " extra", token));
        Assert.False(offers.WasOffered(userId, passphrase, null));
        Assert.False(offers.WasOffered(userId, passphrase, "not*base64url"));
        using var restarted = new PassphraseOffers();
        Assert.False(restarted.WasOffered(userId, passphrase, token));
    }
}
