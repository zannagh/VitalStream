// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Identity;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Accounts;

public sealed class KeyVaultTests
{
    private readonly TestClock clock = new();

    [Fact]
    public void Open_ChecksEveryKeyAgainstItsStoredPublicKey_AndDisposesTheRootKeyOnFailure()
    {
        var userId = Guid.NewGuid();
        var (rootKey, user, groups) = SyntheticKeys.Create(userId);
        groups[3].PublicKey = SyntheticKeys.Create(userId).Groups[3].PublicKey;

        Assert.Throws<CryptographicException>(() => UnlockedKeys.Open(rootKey, user, groups, SyntheticKeys.Anchors()));
        Assert.Throws<ObjectDisposedException>(() => rootKey.SealPrivateKey(SigningKeys.Create(), RootSealSlot.Identity(userId, 1)));
    }

    [Fact]
    public void Vault_GivesKeysOnlyToTheirSessionAndAccount()
    {
        using var vault = new KeyVault(clock);
        var (session, user) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.True(vault.Store(session, user, Unlocked(user), vault.BeginUnlock()));

        Assert.True(vault.IsUnlocked(session, user));
        Assert.False(vault.IsUnlocked(session, Guid.NewGuid()));
        Assert.False(vault.IsUnlocked(Guid.NewGuid(), user));
        Assert.False(vault.TryUse(session, Guid.NewGuid(), keys => keys, out var leaked));
        Assert.Null(leaked);
    }

    [Fact]
    public void Vault_EndsEntriesAfterIdleOrMaxLifetime_AndStepUpAfterTenMinutes()
    {
        using var vault = new KeyVault(clock);
        var (idle, busy, user) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        vault.Store(idle, user, Unlocked(user), vault.BeginUnlock());
        vault.Store(busy, user, Unlocked(user), vault.BeginUnlock());

        clock.Advance(TimeSpan.FromMinutes(9));
        Assert.True(vault.HasRecentPassphrase(busy, user));
        Assert.True(vault.HasRecentPassphrase(idle, user));
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.False(vault.HasRecentPassphrase(busy, user));
        Assert.True(Use(vault, busy, user));
        clock.Advance(TimeSpan.FromMinutes(5));

        // The idle session was only asked about, which is not use.
        Assert.False(vault.IsUnlocked(idle, user));
        Assert.True(Use(vault, busy, user));
        for (var i = 0; i < 8 * 6; i++)
        {
            clock.Advance(TimeSpan.FromMinutes(10));
            Assert.Equal(i < 46, Use(vault, busy, user));
        }
    }

    [Fact]
    public void Lock_Sweep_Replace_AndDispose_ZeroTheKeys()
    {
        var vault = new KeyVault(clock);
        var user = Guid.NewGuid();
        var sessions = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToList();
        var stored = sessions.Select(s => (s, Keys: Unlocked(user))).ToList();
        stored.ForEach(e => vault.Store(e.s, user, e.Keys, vault.BeginUnlock()));
        var replaced = stored[0].Keys;

        vault.Store(sessions[0], user, Unlocked(user), vault.BeginUnlock());
        vault.Lock(sessions[1]);
        clock.Advance(TimeSpan.FromMinutes(10));
        Use(vault, sessions[0], user);
        Use(vault, sessions[3], user);
        clock.Advance(TimeSpan.FromMinutes(6));
        vault.Sweep();
        Assert.Equal([true, false, false, true], sessions.Select(s => vault.IsUnlocked(s, user)));
        vault.Dispose();

        Assert.Equal(0, vault.Count);
        foreach (var keys in stored.Select(e => e.Keys).Prepend(replaced))
        {
            Assert.Throws<ObjectDisposedException>(() => keys.RootKey.SealPrivateKey(keys.IdentityKey!, RootSealSlot.Identity(user, 1)));
        }
    }

    [Fact]
    public async Task StepUpFilter_NeedsAPasskeySignInAtMostTenMinutesOld()
    {
        var (session, userId) = (Guid.NewGuid(), Guid.NewGuid());
        var user = new RequestUser();
        var apple = new RequestUser();
        apple.SignIn(userId, session, clock.GetUtcNow(), SignInMethod.Apple);
        var filter = new OwnerStepUpFilter();
        EndpointFilterDelegate next = _ => ValueTask.FromResult<object?>("allowed");

        Assert.IsNotType<string>(await filter.InvokeAsync(Context(user), next));
        Assert.IsNotType<string>(await filter.InvokeAsync(Context(apple), next));
        user.SignIn(userId, session, clock.GetUtcNow(), SignInMethod.Passkey);
        Assert.Equal("allowed", await filter.InvokeAsync(Context(user), next));
        clock.Advance(KeyVault.StepUpWindow + TimeSpan.FromSeconds(1));
        Assert.IsNotType<string>(await filter.InvokeAsync(Context(user), next));
    }

    [Fact]
    public void Lock_WinsOverAnUnlockThatStartedBeforeIt()
    {
        using var vault = new KeyVault(clock);
        var (session, user) = (Guid.NewGuid(), Guid.NewGuid());
        var early = vault.BeginUnlock();
        vault.Lock(session);
        var keys = Unlocked(user);

        // However long the unlock runs (retried database writes), sweeps keep the lock while it is running.
        clock.Advance(TimeSpan.FromHours(1));
        vault.Sweep();

        Assert.False(vault.Store(session, user, keys, early));
        Assert.False(vault.IsUnlocked(session, user));
        Assert.Throws<ObjectDisposedException>(() => keys.RootKey.SealPrivateKey(keys.IdentityKey!, RootSealSlot.Identity(user, 1)));
        Assert.True(vault.Store(session, user, Unlocked(user), vault.BeginUnlock()));
    }

    [Fact]
    public void LockingTheAccount_RefusesUnlocksStillRunning_InSessionsThatHeldNoKeysYet()
    {
        using var vault = new KeyVault(clock);
        var (acting, other, user) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var inFlight = vault.BeginUnlock();
        Assert.True(vault.Store(acting, user, Unlocked(user), vault.BeginUnlock()));

        vault.LockOthers(user, acting);

        Assert.False(vault.Store(other, user, Unlocked(user), inFlight));
        Assert.True(vault.IsUnlocked(acting, user));
        Assert.True(vault.Store(other, user, Unlocked(user), vault.BeginUnlock()));
        Assert.True(vault.Store(Guid.NewGuid(), Guid.NewGuid(), Unlocked(Guid.NewGuid()), inFlight));
    }

    [Fact]
    public void RefusedStore_LeavesTheSessionsNewerEntryInPlace_AndUsable()
    {
        using var vault = new KeyVault(clock);
        var (session, user) = (Guid.NewGuid(), Guid.NewGuid());
        var early = vault.BeginUnlock();
        vault.Lock(session);
        var late = vault.BeginUnlock();
        var newer = Unlocked(user);
        var stale = Unlocked(user);
        Assert.True(vault.Store(session, user, newer, late));

        Assert.False(vault.Store(session, user, stale, early));

        Assert.True(vault.IsUnlocked(session, user));
        Assert.True(vault.TryUse(session, user, k => ReferenceEquals(k, newer), out var same) && same);
        newer.RootKey.SealPrivateKey(newer.IdentityKey!, RootSealSlot.Identity(user, 1));
        Assert.Throws<ObjectDisposedException>(() => stale.RootKey.SealPrivateKey(stale.IdentityKey!, RootSealSlot.Identity(user, 1)));
    }

    [Fact]
    public void UnlockThatStartedEarlier_NeverReplacesKeysOfOneThatStartedLater()
    {
        using var vault = new KeyVault(clock);
        var (session, user) = (Guid.NewGuid(), Guid.NewGuid());
        var first = vault.BeginUnlock();
        var second = vault.BeginUnlock();
        var later = Unlocked(user);
        Assert.True(vault.Store(session, user, later, second));

        Assert.False(vault.Store(session, user, Unlocked(user), first));

        Assert.True(vault.TryUse(session, user, k => ReferenceEquals(k, later), out var same) && same);
        Assert.True(vault.Store(session, user, Unlocked(user), vault.BeginUnlock()));
    }

    [Fact]
    public void Keys_AreCurrentOnlyForTheEpochAndIdentityKeyTheyWereOpenedWith()
    {
        var userId = Guid.NewGuid();
        var (rootKey, user, groups) = SyntheticKeys.Create(userId);
        using var keys = UnlockedKeys.Open(rootKey, user, groups, SyntheticKeys.Anchors());

        Assert.True(keys.AreCurrentFor(user));
        Assert.False(keys.AreCurrentFor(new Core.Entities.User { Id = userId, Name = "x", KeyEpoch = 2, IdentityPublicKey = user.IdentityPublicKey }));
        Assert.False(keys.AreCurrentFor(new Core.Entities.User { Id = userId, Name = "x", KeyEpoch = 1, IdentityPublicKey = new byte[32] }));
        Assert.False(keys.AreCurrentFor(new Core.Entities.User { Id = userId, Name = "x", KeyEpoch = 1 }));
    }

    private static bool Use(KeyVault vault, Guid session, Guid user) => vault.TryUse(session, user, _ => true, out _);

    private static UnlockedKeys Unlocked(Guid userId)
    {
        var (rootKey, user, groups) = SyntheticKeys.Create(userId);
        return UnlockedKeys.Open(rootKey, user, groups, SyntheticKeys.Anchors());
    }

    private EndpointFilterInvocationContext Context(RequestUser user)
    {
        var services = new ServiceCollection().AddSingleton(user).AddSingleton<TimeProvider>(clock).BuildServiceProvider();
        return EndpointFilterInvocationContext.Create(new DefaultHttpContext { RequestServices = services });
    }
}
