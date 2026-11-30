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

        var hash = TokenHash.Compute(pepper, Token);

        Assert.Equal(TokenHash.Size, hash.Length);
        Assert.Equal(hash, TokenHash.Compute(pepper, Token));
        Assert.NotEqual(hash, TokenHash.Compute(other, Token));
        Assert.NotEqual(hash, TokenHash.Compute(pepper, Token + "x"));
        Assert.NotEqual(hash, SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Token)));
        Assert.NotEqual(hash, CredentialRowMac.Compute(pepper, System.Text.Encoding.UTF8.GetBytes(Token)));
    }
}
