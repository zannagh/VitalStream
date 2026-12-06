// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>
/// Removes browser readers the newest vouched manifest no longer lists: the phone removed them, after a stop from the web,
/// at expiry or on its own. A reader the manifest still lists stays, stopped or expired, with its last use, so the phone
/// and the devices page still show it until the phone signs its removal. Wraps go with their grant.
/// </summary>
internal static class BrowserGrantSweep
{
    /// <summary>Runs in the caller's transaction, against the pin the anchor vouched for.</summary>
    public static async Task RunAsync(VitalStreamDbContext context, PhoneManifestPin pin, CancellationToken cancellationToken)
    {
        var listed = pin.Grants.Select(g => g.GrantId).ToList();
        await context.BrowserGrants.Where(g => !listed.Contains(g.Id)).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>The readers that count against <see cref="BrowserReaderPolicy.MaxGrants"/>: neither stopped nor expired.</summary>
    public static Task<int> LiveCountAsync(VitalStreamDbContext context, DateTimeOffset now, CancellationToken cancellationToken) =>
        context.BrowserGrants.CountAsync(g => g.StoppedAt == null && g.ExpiresAt > now, cancellationToken);
}
