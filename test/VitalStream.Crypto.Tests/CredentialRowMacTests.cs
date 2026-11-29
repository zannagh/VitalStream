// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Crypto.Tests;

public sealed class CredentialRowMacTests
{
    [Fact]
    public void Tag_HoldsOnlyForTheSameFieldsAndPepper()
    {
        using var pepper = Pepper.Create("synthetic-1");
        using var other = Pepper.Create("synthetic-2");
        var fields = RandomNumberGenerator.GetBytes(48);
        var mac = CredentialRowMac.Compute(pepper, fields);

        Assert.Equal(CredentialRowMac.Size, mac.Length);
        Assert.True(CredentialRowMac.Matches(pepper, fields, mac));
        Assert.False(CredentialRowMac.Matches(other, fields, mac));
        var changed = fields.ToArray();
        changed[0] ^= 1;
        Assert.False(CredentialRowMac.Matches(pepper, changed, mac));
        Assert.False(CredentialRowMac.Matches(pepper, fields, mac[..^1]));
        Assert.False(CredentialRowMac.Matches(pepper, fields, []));
    }

    [Fact]
    public void Tag_IsNotThePepperItself_NorAPlainHmacUnderIt()
    {
        using var pepper = Pepper.Create("synthetic-1");
        var fields = RandomNumberGenerator.GetBytes(16);
        var raw = pepper.Export();
        try
        {
            Assert.NotEqual(HMACSHA256.HashData(raw, fields), CredentialRowMac.Compute(pepper, fields));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }
}
