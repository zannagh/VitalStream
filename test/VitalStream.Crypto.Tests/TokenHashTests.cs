// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Crypto.Tests;

public sealed class TokenHashTests
{
    [Fact]
    public void Hash_DependsOnThePepper_AndIsNotThePlainHash()
    {
        using var pepper = Pepper.Create("1");
        using var other = Pepper.Create("2");
        const string Token = "c3ludGhldGljLXRva2Vu";

        var hash = TokenHash.Compute(pepper, TokenHash.CodePurpose, Token);

        Assert.Equal(TokenHash.Size, hash.Length);
        Assert.Equal(hash, TokenHash.Compute(pepper, TokenHash.CodePurpose, Token));
        Assert.NotEqual(hash, TokenHash.Compute(other, TokenHash.CodePurpose, Token));
        Assert.NotEqual(hash, TokenHash.Compute(pepper, TokenHash.CodePurpose, Token + "x"));
        Assert.NotEqual(hash, TokenHash.Compute(pepper, TokenHash.SessionPurpose, Token));
        Assert.NotEqual(hash, SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Token)));
        Assert.NotEqual(hash, CredentialRowMac.Compute(pepper, System.Text.Encoding.UTF8.GetBytes(Token)));
    }
}
