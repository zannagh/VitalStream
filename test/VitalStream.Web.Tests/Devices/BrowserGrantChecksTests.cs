// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Immutable;
using System.Security.Cryptography;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Core.Entities;
using VitalStream.Crypto.ReaderGrants;

namespace VitalStream.Web.Tests.Devices;

/// <summary>The checks of a grant upload that need no database.</summary>
public sealed class BrowserGrantChecksTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Shape_NeedsEveryFieldAtItsSize_AndDistinctWrapIds()
    {
        var wrap = Wrap("sleep");

        Assert.True(BrowserGrantChecks.HasValidShape(Upload(wrap)));
        Assert.False(BrowserGrantChecks.HasValidShape(null));
        Assert.False(BrowserGrantChecks.HasValidShape(Upload(wrap) with { Secret = new byte[15] }));
        Assert.False(BrowserGrantChecks.HasValidShape(Upload(wrap) with { Grant = new byte[BrowserGrantChecks.MaxGrantBytes + 1] }));
        Assert.False(BrowserGrantChecks.HasValidShape(Upload(wrap) with { RequestId = Guid.Empty }));
        Assert.False(BrowserGrantChecks.HasValidShape(Upload()));
        Assert.False(BrowserGrantChecks.HasValidShape(Upload(wrap, wrap)));
        Assert.False(BrowserGrantChecks.HasValidShape(Upload(wrap with { Enc = new byte[31] })));
        Assert.False(BrowserGrantChecks.HasValidShape(Upload(wrap with { Ciphertext = new byte[49] })));
        Assert.False(BrowserGrantChecks.HasValidShape(Upload(wrap with { Group = null })));
    }

    [Fact]
    public void Wraps_MustCoverEachGroupOnce_AtItsEpoch()
    {
        var grant = new BrowserGrant(
            Guid.NewGuid(), Guid.NewGuid(), 1, ImmutableArray.Create(new byte[32]), [new GrantGroup("activity", 1), new GrantGroup("sleep", 2)], Guid.NewGuid(), 1, 2);

        Assert.True(BrowserGrantChecks.WrapsMatch(grant, [Wrap("activity"), Wrap("sleep", 2)]));
        Assert.False(BrowserGrantChecks.WrapsMatch(grant, [Wrap("activity"), Wrap("sleep")]));
        Assert.False(BrowserGrantChecks.WrapsMatch(grant, [Wrap("activity")]));
        Assert.False(BrowserGrantChecks.WrapsMatch(grant, [Wrap("activity"), Wrap("activity"), Wrap("sleep", 2)]));
    }

    [Fact]
    public void Request_IsAnsweredOnlyWithItsSecret_WhileOpen()
    {
        var secret = RandomNumberGenerator.GetBytes(16);
        var request = new BrowserReaderRequest { PublicKey = new byte[32], SecretHash = SHA256.HashData(secret), ExpiresAt = Now.AddMinutes(1) };

        Assert.True(BrowserGrantChecks.AnswersRequest(request, secret, Now));
        Assert.False(BrowserGrantChecks.AnswersRequest(request, RandomNumberGenerator.GetBytes(16), Now));
        Assert.False(BrowserGrantChecks.AnswersRequest(request, secret, Now.AddMinutes(1)));
        Assert.False(BrowserGrantChecks.AnswersRequest(null, secret, Now));
    }

    [Fact]
    public void SignIn_CountsForTwelveHours()
    {
        Assert.True(BrowserReaderPolicy.IsRecentSignIn(Now.AddHours(-12).AddSeconds(1), Now));
        Assert.False(BrowserReaderPolicy.IsRecentSignIn(Now.AddHours(-12), Now));
        Assert.False(BrowserReaderPolicy.IsRecentSignIn(Now.AddSeconds(1), Now));
        Assert.False(BrowserReaderPolicy.IsRecentSignIn(null, Now));
    }

    private static BrowserGrantWrapUpload Wrap(string group, long epoch = 1) => new(Guid.NewGuid(), group, epoch, new byte[32], new byte[48]);

    private static BrowserGrantUpload Upload(params BrowserGrantWrapUpload[] wraps) => new(Guid.NewGuid(), new byte[16], new byte[100], wraps);
}
