// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneKeys;

/// <summary>
/// Older phone-signed manifests of an account, served only when they lie on the chain that ends in the head the anchor
/// vouches for: walking back from that head, each stored row must hash to the previous hash (field 8) of the one after it
/// and carry its own counter and account. A row a database writer changed, inserted or removed breaks the walk, and nothing
/// is served. Readers check the chain against their own pin again.
/// </summary>
public static class PhoneManifestHistory
{
    /// <summary>The most manifests one answer holds; a reader further behind asks again after the last one.</summary>
    public const int MaxPerPage = 32;

    /// <summary>
    /// The manifests after counter <paramref name="after"/>, oldest first, at most <see cref="MaxPerPage"/>; empty when
    /// the reader is at the head or past it. Null when the stored rows do not form the chain up to the vouched head.
    /// </summary>
    public static async Task<IReadOnlyList<byte[]>?> ReadAfterAsync(
        VitalStreamDbContext context,
        PhoneManifestHead head,
        long after,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(head);
        ArgumentOutOfRangeException.ThrowIfNegative(after);
        var top = head.Row.Counter;
        if (after >= top)
        {
            return [];
        }

        var rows = await context.PhoneManifests.AsNoTracking()
            .Where(r => r.Counter > after && r.Counter <= top)
            .OrderByDescending(r => r.Counter)
            .Select(r => new { r.Counter, r.Signed })
            .ToListAsync(cancellationToken);
        var chain = new List<byte[]>(rows.Count);
        var expected = head.Row.Hash;
        var counter = top;
        foreach (var row in rows)
        {
            if (row.Counter != counter || Previous(row.Signed, head.Pin.UserId, counter, expected) is not { } previous)
            {
                return null;
            }

            chain.Add(row.Signed);
            expected = previous;
            counter--;
        }

        if (counter != after)
        {
            return null;
        }

        chain.Reverse();
        return chain.Count > MaxPerPage ? chain.GetRange(0, MaxPerPage) : chain;
    }

    // The previous hash of a row that is the expected manifest of this account at this counter; null otherwise.
    private static byte[]? Previous(byte[] signed, Guid userId, long counter, byte[] expected)
    {
        if (!SHA256.HashData(signed).AsSpan().SequenceEqual(expected))
        {
            return null;
        }

        try
        {
            var link = PhoneManifestLink.Read(signed);
            return link.UserId == userId && link.Counter == counter ? link.PreviousHash : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
