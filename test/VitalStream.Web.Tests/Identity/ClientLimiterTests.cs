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
    public void UnderTablePressure_IPv6IsAggregatedBy48Then32_BeforeTheSharedOverflow()
    {
        var limiter = new ClientLimiter(5, TimeSpan.FromMinutes(1), 10, clock);
        for (var i = 0; i < 8; i++)
        {
            limiter.TryAcquire([$"203.0.113.{i}"]);
        }

        Assert.Equal("2001:db8:1::/48", Take(limiter, "2001:db8:1:1::1"));
        Assert.Equal("2001:db8:1::/48", Take(limiter, "2001:db8:1:2::1"));
        Assert.Equal("2001:db8::/32", Take(limiter, "2001:db8:2:1::1"));
        Assert.Equal(ClientLimiter.Overflow, Take(limiter, "2001:db9::1"));
        Assert.Equal("203.0.113.0", limiter.Resolve(["203.0.113.0"]));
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
    public void ManyClients_AreBounded_AndShareAnOverflowWindow()
    {
        var limiter = new ClientLimiter(2, TimeSpan.FromMinutes(1), 100, clock);

        for (var i = 0; i < 100; i++)
        {
            limiter.TryAcquire([$"client-{i}"]);
        }

        Assert.True(limiter.TryAcquire(["new-1"]));
        Assert.True(limiter.TryAcquire(["new-2"]));
        Assert.False(limiter.TryAcquire(["new-3"]));
        Assert.Equal(101, limiter.TrackedClients);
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
