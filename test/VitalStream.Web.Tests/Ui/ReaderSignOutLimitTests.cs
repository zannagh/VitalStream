// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Logging.Abstractions;
using VitalStream.Web.Ui;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Stopping the reader at sign-out is best effort: no error and no wait of it reaches the sign-out.</summary>
public sealed class ReaderSignOutLimitTests
{
    private readonly ReaderSignOut signOut = new(null!, NullLogger<ReaderSignOut>.Instance);

    [Fact]
    public async Task AStopThatThrows_IsSwallowed()
    {
        await signOut.TryAsync(_ => throw new InvalidOperationException("synthetic"), TimeSpan.FromSeconds(30));
        await signOut.TryAsync(_ => Task.FromException(new InvalidOperationException("synthetic")), TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task AStopThatHangs_IsGivenUpAndCancelled()
    {
        var token = CancellationToken.None;
        var stop = signOut.TryAsync(
            cancellation =>
            {
                token = cancellation;
                return new TaskCompletionSource().Task;
            },
            TimeSpan.FromMilliseconds(50));

        await stop.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(token.CanBeCanceled);
    }
}
