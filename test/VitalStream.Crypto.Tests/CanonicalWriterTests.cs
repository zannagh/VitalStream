// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.Tests;

public sealed class CanonicalWriterTests
{
    [Fact]
    public void Field_IsBigEndianLengthThenBytes()
    {
        var encoded = new CanonicalWriter().Add("VS1").Add([]).Add(-1L).ToArray();

        Assert.Equal("0003565331" + "0000" + "0008ffffffffffffffff", Convert.ToHexStringLower(encoded));
    }

    [Fact]
    public void Uuid_IsNetworkByteOrder()
    {
        var encoded = new CanonicalWriter().Add(Guid.Parse("00112233-4455-6677-8899-aabbccddeeff")).ToArray();

        Assert.Equal("0010" + "00112233445566778899aabbccddeeff", Convert.ToHexStringLower(encoded));
    }

    [Fact]
    public void FieldBoundaries_AreUnambiguous()
    {
        var joined = new CanonicalWriter().Add("ab").Add("c").ToArray();
        var split = new CanonicalWriter().Add("a").Add("bc").ToArray();

        Assert.NotEqual(joined, split);
    }

    [Fact]
    public void LongestField_IsAcceptedAndOneMoreByteIsNot()
    {
        var writer = new CanonicalWriter();

        writer.Add(new byte[CanonicalWriter.MaxFieldLength]);

        Assert.Throws<ArgumentException>(() => writer.Add(new byte[CanonicalWriter.MaxFieldLength + 1]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("vit\u00e4ls")]
    [InlineData("two words")]
    [InlineData("tab\there")]
    public void AsciiIdentifier_RejectsEmptyNonAsciiAndWhitespace(string value)
    {
        Assert.Throws<ArgumentException>(() => new CanonicalWriter().AddAscii(value));
    }

    [Fact]
    public void AsciiIdentifier_EncodesLikeAString()
    {
        Assert.Equal(new CanonicalWriter().Add("vitals").ToArray(), new CanonicalWriter().AddAscii("vitals").ToArray());
    }

    [Fact]
    public void InvalidUtf16_IsRejectedInsteadOfReplaced()
    {
        Assert.ThrowsAny<ArgumentException>(() => new CanonicalWriter().Add("\ud800"));
    }
}
