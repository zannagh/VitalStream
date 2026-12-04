// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Loads credentials one by one with only what their tag covers, so that a row nobody can read is left out instead of
/// failing them all.
/// </summary>
internal static class ReadableCredentials
{
    public static async Task<(List<ApiCredential> Rows, List<Guid> Unreadable)> LoadAsync(IQueryable<ApiCredential> query, CancellationToken cancellationToken)
    {
        var rows = new List<ApiCredential>();
        var unreadable = new List<Guid>();
        foreach (var id in await query.AsNoTracking().Select(c => c.Id).ToListAsync(cancellationToken))
        {
            try
            {
                if (await Tagged(query.AsNoTracking().Where(c => c.Id == id)).SingleOrDefaultAsync(cancellationToken) is { } row)
                {
                    rows.Add(row);
                }
            }
            catch (Exception exception) when (IsUnreadable(exception))
            {
                unreadable.Add(id);
            }
        }

        return (rows, unreadable);
    }

    /// <summary>Whether loading a row failed on what it holds, and not on the database being away.</summary>
    public static bool IsUnreadable(Exception exception) =>
        IsBadValue(exception) || (exception is InvalidOperationException and not ObjectDisposedException && IsBadValue(exception.InnerException));

    // What reading a value that does not fit its column's type throws. Of the argument errors only these two: a date out of
    // range, and text that is not valid UTF-8.
    private static bool IsBadValue(Exception? exception) =>
        exception is InvalidCastException or OverflowException or ArgumentOutOfRangeException or DecoderFallbackException;

    private static IQueryable<ApiCredential> Tagged(IQueryable<ApiCredential> query) => query.Select(c => new ApiCredential
    {
        Id = c.Id, UserId = c.UserId, Name = c.Name, Verifier = c.Verifier, Scopes = c.Scopes, KeyEpoch = c.KeyEpoch, PublicKey = c.PublicKey,
        WebhookId = c.WebhookId, CreatedAt = c.CreatedAt, ExpiresAt = c.ExpiresAt, RevokedAt = c.RevokedAt,
        RowMac = c.RowMac, IssuedBy = c.IssuedBy, PublicKeyFrom = c.PublicKeyFrom,
    });
}
