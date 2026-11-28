// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Web.Tests.Accounts;

public sealed class KdfQueueTests
{
    [Fact]
    public async Task Queue_RefusesASecondJobOfTheSameAccount_WithoutWaiting()
    {
        using var queue = new KdfQueue(TimeSpan.FromSeconds(10));
        using var release = new ManualResetEventSlim();
        var account = Guid.NewGuid();
        var first = queue.RunAsync(account, () => release.Wait(TimeSpan.FromSeconds(10)), CancellationToken.None);

        var second = await queue.RunAsync(account, () => true, CancellationToken.None);
        release.Set();

        Assert.Equal(KdfQueueStatus.AccountBusy, second.Status);
        Assert.Equal((KdfQueueStatus.Done, true), await first);
        Assert.Equal(KdfQueueStatus.Done, (await queue.RunAsync(account, () => 1, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Queue_RunsTwoAccountsAtOnce_AndAThirdWaitsWithinTheBudget()
    {
        using var queue = new KdfQueue(TimeSpan.FromSeconds(10));
        using var release = new ManualResetEventSlim();
        var running = 0;
        var peak = 0;
        int Work()
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref peak, now);
            release.Wait(TimeSpan.FromSeconds(10));
            Interlocked.Decrement(ref running);
            return now;
        }

        var jobs = Enumerable.Range(0, 3).Select(_ => queue.RunAsync(Guid.NewGuid(), Work, CancellationToken.None)).ToList();
        await WaitUntil(() => Volatile.Read(ref running) == KdfQueue.Slots);
        release.Set();
        var results = await Task.WhenAll(jobs);

        Assert.All(results, r => Assert.Equal(KdfQueueStatus.Done, r.Status));
        Assert.Equal(KdfQueue.Slots, peak);
    }

    [Fact]
    public async Task Queue_GivesUpAfterTheWaitBudget_WithoutRunningTheJob()
    {
        using var queue = new KdfQueue(TimeSpan.FromMilliseconds(200));
        using var release = new ManualResetEventSlim();
        var held = Enumerable.Range(0, KdfQueue.Slots)
            .Select(_ => queue.RunAsync(Guid.NewGuid(), () => release.Wait(TimeSpan.FromSeconds(10)), CancellationToken.None))
            .ToList();
        var ran = false;

        var late = await queue.RunAsync(Guid.NewGuid(), () => ran = true, CancellationToken.None);
        release.Set();
        await Task.WhenAll(held);

        Assert.Equal(KdfQueueStatus.TimedOut, late.Status);
        Assert.False(ran);
    }

    [Fact]
    public void Policy_StoresParametersStrictly_AndAsksForARewrapLikeTheSuite()
    {
        var policy = new KdfPolicy();

        Assert.Equal(KdfParameters.Floor, KdfPolicy.FromJson(KdfPolicy.ToJson(KdfParameters.Floor)));
        Assert.Null(KdfPolicy.FromJson(KdfPolicy.RecoveryJson));
        Assert.Null(KdfPolicy.FromJson("""{"alg":"argon2id","m_kib":65536,"t":3}"""));
        Assert.Null(KdfPolicy.FromJson("""{"alg":"argon2id","m_kib":"x","t":3,"p":1}"""));
        Assert.Null(KdfPolicy.FromJson("not json"));
        foreach (var stored in new[] { KdfParameters.Floor, KdfParameters.Default, KdfParameters.Ceiling, KdfParameters.Default with { Iterations = 2 } })
        {
            Assert.Equal(stored.NeedsRewrap, policy.NeedsRewrap(stored));
        }
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while ((current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(10, limit.Token);
        }
    }
}
