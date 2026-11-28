// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Web.Identity;

namespace VitalStream.Web.Tests.Identity;

public sealed class AccountNameTests
{
    [Theory]
    [InlineData("Synthetic Owner", "Synthetic Owner")]
    [InlineData("  padded  ", "padded")]
    [InlineData("Re\u0301ne\u0301", "R\u00e9n\u00e9")]
    [InlineData("\u5c71\u7530", "\u5c71\u7530")]
    public void Name_IsTrimmedAndNormalizedToNfc(string input, string expected)
    {
        Assert.True(AccountNames.TryNormalize(input, out var name));
        Assert.Equal(expected, name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("zero\u200bwidth")]
    [InlineData("bidi\u202eoverride")]
    [InlineData("soft\u00adhyphen")]
    [InlineData("line\nbreak")]
    [InlineData("line\u2028separator")]
    [InlineData("private\ue000use")]
    [InlineData("lone\ud800surrogate")]
    public void InvisibleOrLayoutCharacters_AreRefused(string? input)
    {
        Assert.False(AccountNames.TryNormalize(input, out _));
    }

    [Fact]
    public void Name_IsAtMost64Characters()
    {
        Assert.True(AccountNames.TryNormalize(new string('n', AccountNames.MaxLength), out _));
        Assert.False(AccountNames.TryNormalize(new string('n', AccountNames.MaxLength + 1), out _));
    }
}
