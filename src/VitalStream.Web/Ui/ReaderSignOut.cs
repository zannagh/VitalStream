// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;

namespace VitalStream.Web.Ui;

/// <summary>
/// What an explicit sign-out does to this browser's reader: the browser is told to delete it
/// (<see cref="ReaderForgetSignal"/>), and the server stops the account's grant the form named. The stop is best effort:
/// it never fails the sign-out and holds it up for <see cref="StopLimit"/> at most.
/// </summary>
public sealed partial class ReaderSignOut(BrowserReaderGrants grants, ILogger<ReaderSignOut> logger)
{
    public const string Category = "VitalStream.Web.Ui.ReaderSignOut";

    public static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Call once the session has ended. <paramref name="reader"/> is the grant id the page's script filled in, or
    /// nothing; one that is not the account's stops nothing.
    /// </summary>
    public async Task FinishAsync(HttpResponse response, Guid? userId, string? reader)
    {
        ReaderForgetSignal.Write(response);
        if (userId is { } account && Guid.TryParse(reader, out var grantId))
        {
            await TryAsync(cancellation => grants.StopAsync(account, grantId, cancellation), StopLimit);
        }
    }

    /// <summary>Runs <paramref name="stop"/>, giving up after <paramref name="limit"/>; never throws.</summary>
    public async Task TryAsync(Func<CancellationToken, Task> stop, TimeSpan limit)
    {
        // Not the request's token: a browser that leaves early still wants its reader stopped.
        using var cancellation = new CancellationTokenSource(limit);
        try
        {
            await stop(cancellation.Token).WaitAsync(limit);
        }
        catch (Exception exception)
        {
            LogNotStopped(exception.GetType().FullName ?? "unknown");
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "A sign-out could not stop the browser's reader ({ThrownType})")]
    private partial void LogNotStopped(string thrownType);
}
