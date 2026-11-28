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
        var a = ClientKey.For(IPAddress.Parse(first));
        var b = ClientKey.For(IPAddress.Parse(second));

        Assert.Equal(same, a == b);
    }

    [Fact]
    public void Window_GrantsItsPermits_ThenRefuses_UntilItRollsOver()
    {
        var limiter = new ClientLimiter(3, TimeSpan.FromMinutes(1), 10, clock);

        Assert.All(Enumerable.Range(0, 3), _ => Assert.True(limiter.TryAcquire("a")));
        Assert.False(limiter.TryAcquire("a"));
        Assert.True(limiter.TryAcquire("b"));

        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(limiter.TryAcquire("a"));
    }

    [Fact]
    public void ManyClients_AreBounded_AndShareAnOverflowWindow()
    {
        var limiter = new ClientLimiter(2, TimeSpan.FromMinutes(1), 100, clock);

        for (var i = 0; i < 100; i++)
        {
            limiter.TryAcquire($"client-{i}");
        }

        Assert.True(limiter.TryAcquire("new-1"));
        Assert.True(limiter.TryAcquire("new-2"));
        Assert.False(limiter.TryAcquire("new-3"));
        Assert.Equal(101, limiter.TrackedClients);
    }

    [Fact]
    public void ExpiredWindows_MakeRoomForNewClients()
    {
        var limiter = new ClientLimiter(1, TimeSpan.FromMinutes(1), 10, clock);
        for (var i = 0; i < 10; i++)
        {
            limiter.TryAcquire($"client-{i}");
        }

        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.True(limiter.TryAcquire("newcomer"));
        Assert.Equal(1, limiter.TrackedClients);
    }
}
