// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Tests.Identity;

public sealed class ClientLimiterTests
{
    private readonly TestClock clock = new();

    [Theory]
    [InlineData("2001:db8:1:2:aaaa::1", "2001:db8:1:2:ffff:ffff:ffff:ffff", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    [InlineData("203.0.113.7", "203.0.113.8", false)]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7", true)]
    public void Keys_GroupIPv6By64_AndIPv4ByAddress(string first, string second, bool same)
    {
        var a = ClientKey.For(IPAddress.Parse(first))[0];
        var b = ClientKey.For(IPAddress.Parse(second))[0];

        Assert.Equal(same, a == b);
    }

    [Fact]
    public void IPv6Keys_GoFrom64To48To32()
    {
        Assert.Equal(
            ["2001:db8:1:2::/64", "2001:db8:1::/48", "2001:db8::/32"],
            ClientKey.For(IPAddress.Parse("2001:db8:1:2:aaaa::1")));
        Assert.Equal(["203.0.113.7"], ClientKey.For(IPAddress.Parse("203.0.113.7")));
    }

    [Fact]
    public void UnderTablePressure_IPv6IsAggregatedBy48Then32_ThenTheOldestIsEvicted()
    {
        var limiter = new ClientLimiter(5, TimeSpan.FromMinutes(1), 10, clock);
        for (var i = 0; i < 8; i++)
        {
            limiter.TryAcquire([$"203.0.113.{i}"]);
        }

        Assert.Equal("2001:db8:1::/48", Take(limiter, "2001:db8:1:1::1"));
        Assert.Equal("2001:db8:1::/48", Take(limiter, "2001:db8:1:2::1"));
        Assert.Equal("2001:db8::/32", Take(limiter, "2001:db8:2:1::1"));
        Assert.Equal("2001:db9::/32", Take(limiter, "2001:db9::1"));
        Assert.Equal(10, limiter.TrackedClients);
        Assert.Equal("203.0.113.1", limiter.Resolve(["203.0.113.1"]));
        Assert.True(limiter.HasPermit(["203.0.113.0"]));
    }

    [Fact]
    public void HasPermit_DoesNotTakeOne()
    {
        var limiter = new ClientLimiter(1, TimeSpan.FromMinutes(1), 10, clock);

        Assert.True(limiter.HasPermit(["a"]));
        Assert.True(limiter.HasPermit(["a"]));
        Assert.True(limiter.TryAcquire(["a"]));
        Assert.False(limiter.HasPermit(["a"]));
    }

    [Fact]
    public void Window_GrantsItsPermits_ThenRefuses_UntilItRollsOver()
    {
        var limiter = new ClientLimiter(3, TimeSpan.FromMinutes(1), 10, clock);

        Assert.All(Enumerable.Range(0, 3), _ => Assert.True(limiter.TryAcquire(["a"])));
        Assert.False(limiter.TryAcquire(["a"]));
        Assert.True(limiter.TryAcquire(["b"]));

        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(limiter.TryAcquire(["a"]));
    }

    [Fact]
    public void WeightedTake_TakesAllOrNothing_AndRefusesMoreThanAWindowHolds()
    {
        var limiter = new ClientLimiter(10, TimeSpan.FromMinutes(1), 10, clock);

        Assert.False(limiter.TryAcquire(["a"], 11));
        Assert.True(limiter.TryAcquire(["a"], 7));
        Assert.False(limiter.TryAcquire(["a"], 4));
        Assert.True(limiter.TryAcquire(["a"], 3));
        Assert.False(limiter.TryAcquire(["a"]));
        Assert.Throws<ArgumentOutOfRangeException>(() => limiter.TryAcquire(["a"], 0));

        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(limiter.TryAcquire(["a"], 10));
    }

    [Fact]
    public void ManyClients_AreBounded_ByEvictingTheOldest_WithoutASharedWindow()
    {
        var limiter = new ClientLimiter(2, TimeSpan.FromMinutes(1), 100, clock);

        for (var i = 0; i < 100; i++)
        {
            limiter.TryAcquire([$"client-{i}"]);
            limiter.TryAcquire([$"client-{i}"]);
        }

        Assert.All(Enumerable.Range(0, 50), i => Assert.True(limiter.TryAcquire([$"new-{i}"])));
        Assert.Equal(100, limiter.TrackedClients);
        Assert.True(limiter.HasPermit(["client-0"]));
        Assert.False(limiter.TryAcquire(["client-99"]));
        Assert.True(limiter.TryAcquire(["new-0"]));
        Assert.False(limiter.TryAcquire(["new-0"]));
    }

    [Fact]
    public void Eviction_UsesTheCurrentPositionOfAKeyThatWasSweptAndMadeAgain()
    {
        var limiter = new ClientLimiter(1, TimeSpan.FromMinutes(1), 4, clock);
        foreach (var key in new[] { "a", "b", "c" })
        {
            limiter.TryAcquire([key]);
        }

        clock.Advance(TimeSpan.FromSeconds(61));
        limiter.TryAcquire(["d"]);
        limiter.TryAcquire(["e"]); // full: sweeps a, b and c
        limiter.TryAcquire(["a"]); // made again, now newer than d and e
        limiter.TryAcquire(["f"]);

        limiter.TryAcquire(["g"]); // full again: evicts the oldest live window, d, not a by its old position

        Assert.Equal(4, limiter.TrackedClients);
        Assert.False(limiter.HasPermit(["a"]));
        Assert.True(limiter.HasPermit(["d"]));
    }

    [Fact]
    public void ExpiredWindows_MakeRoomForNewClients()
    {
        var limiter = new ClientLimiter(1, TimeSpan.FromMinutes(1), 10, clock);
        for (var i = 0; i < 10; i++)
        {
            limiter.TryAcquire([$"client-{i}"]);
        }

        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.True(limiter.TryAcquire(["newcomer"]));
        Assert.Equal(1, limiter.TrackedClients);
    }

    private static string Take(ClientLimiter limiter, string address)
    {
        var keys = ClientKey.For(IPAddress.Parse(address));
        var key = limiter.Resolve(keys);
        limiter.TryAcquire(keys);
        return key;
    }
}
