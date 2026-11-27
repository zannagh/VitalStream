// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Connections;

namespace VitalStream.Web.Hosting;

/// <summary>
/// Caps the open connections of one listener. Kestrel's own setting applies to every listener, so it cannot leave
/// the health port out.
/// </summary>
public sealed class ConnectionQuota(long limit)
{
    private long open;

    /// <summary>A connection over the limit is closed at once, before any byte is read.</summary>
    public async Task RunAsync(ConnectionContext connection, ConnectionDelegate next)
    {
        if (Interlocked.Increment(ref open) > limit)
        {
            Interlocked.Decrement(ref open);
            return;
        }

        try
        {
            await next(connection);
        }
        finally
        {
            Interlocked.Decrement(ref open);
        }
    }
}
