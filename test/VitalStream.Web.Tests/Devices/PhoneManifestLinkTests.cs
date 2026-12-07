// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Web.Tests.Devices;

/// <summary>Reading where a signed phone manifest sits in its chain, without accepting it.</summary>
public sealed class PhoneManifestLinkTests
{
    [Fact]
    public void Link_NamesTheAccountCounterAndPreviousHash_AndMalformedBytesAreRefused()
    {
        var userId = Guid.NewGuid();
        using var chain = new SyntheticPhoneChain(userId);
        var run = chain.Run(2, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        var genesis = PhoneManifestLink.Read(run[0]);
        var second = PhoneManifestLink.Read(run[1]);

        Assert.Equal((userId, 1L), (genesis.UserId, genesis.Counter));
        Assert.Empty(genesis.PreviousHash);
        Assert.Equal((userId, 2L), (second.UserId, second.Counter));
        Assert.Equal(SHA256.HashData(run[0]), second.PreviousHash);
        Assert.Throws<PhoneManifestException>(() => PhoneManifestLink.Read([.. run[1], 0]));
    }
}
