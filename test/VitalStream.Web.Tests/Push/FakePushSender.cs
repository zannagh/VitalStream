// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;
using VitalStream.Authentication.Push;

namespace VitalStream.Web.Tests.Push;

/// <summary>Stands in for APNs: records each hint's device token and answers with <see cref="Answer"/>.</summary>
internal sealed class FakePushSender : IPushHintSender
{
    private readonly SemaphoreSlim sent = new(0);

    public ConcurrentQueue<string> Tokens { get; } = new();

    public PushResult Answer { get; set; } = PushResult.Sent;

    public Task<PushResult> SendAsync(string deviceToken, CancellationToken cancellationToken)
    {
        Tokens.Enqueue(deviceToken);
        sent.Release();
        return Task.FromResult(Answer);
    }

    /// <summary>Waits for the next hint; false if none comes within <paramref name="timeout"/>.</summary>
    public Task<bool> NextAsync(TimeSpan timeout) => sent.WaitAsync(timeout);
}
