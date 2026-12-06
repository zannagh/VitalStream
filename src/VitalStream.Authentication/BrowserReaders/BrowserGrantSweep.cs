// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>
/// Removes browser readers that can never read again: expired ones, and ones the newest vouched manifest no longer lists
/// (the phone removed them, after a stop from the web or on its own). A reader stopped from the web stays while the
/// manifest still lists it, so the phone sees it and signs its removal. Wraps go with their grant.
/// </summary>
internal static class BrowserGrantSweep
{
    /// <summary>Runs in the caller's transaction, against the pin the anchor vouched for.</summary>
    public static async Task RunAsync(VitalStreamDbContext context, PhoneManifestPin pin, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var listed = pin.Grants.Select(g => g.GrantId).ToList();
        await context.BrowserGrants.Where(g => g.ExpiresAt <= now || !listed.Contains(g.Id)).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>The readers that count against <see cref="BrowserReaderPolicy.MaxGrants"/>: neither stopped nor expired.</summary>
    public static Task<int> LiveCountAsync(VitalStreamDbContext context, DateTimeOffset now, CancellationToken cancellationToken) =>
        context.BrowserGrants.CountAsync(g => g.StoppedAt == null && g.ExpiresAt > now, cancellationToken);
}
