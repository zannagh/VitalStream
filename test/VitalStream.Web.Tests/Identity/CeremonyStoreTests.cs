// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Passkeys;

namespace VitalStream.Web.Tests.Identity;

public sealed class CeremonyStoreTests
{
    private readonly TestClock clock = new();

    [Fact]
    public void Ceremony_CanBeTakenOnce()
    {
        var store = new CeremonyStore(clock);
        var handle = store.Begin("state")!;

        Assert.Equal("state", store.Take<string>(handle));
        Assert.Null(store.Take<string>(handle));
    }

    [Fact]
    public void ExpiredCeremony_IsGone()
    {
        var store = new CeremonyStore(clock);
        var handle = store.Begin("state")!;

        clock.Advance(CeremonyStore.Lifetime);

        Assert.Null(store.Take<string>(handle));
    }

    [Fact]
    public void CeremonyOfAnotherKind_IsNotReturned_AndIsUsedUp()
    {
        var store = new CeremonyStore(clock);
        var handle = store.Begin("state")!;

        Assert.Null(store.Take<int[]>(handle));
        Assert.Null(store.Take<string>(handle));
    }

    [Fact]
    public void FullStore_RefusesNewCeremonies_UntilOldOnesExpire()
    {
        var store = new CeremonyStore(clock);
        for (var i = 0; i < CeremonyStore.Capacity; i++)
        {
            Assert.NotNull(store.Begin(i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        Assert.Null(store.Begin("one too many"));
        clock.Advance(CeremonyStore.Lifetime);
        Assert.NotNull(store.Begin("after expiry"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown")]
    public void UnknownHandle_FindsNothing(string? handle)
    {
        Assert.Null(new CeremonyStore(clock).Take<string>(handle));
    }
}
