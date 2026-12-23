// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneKeys;

/// <summary>Reads an account's newest phone-signed manifest and pin, and has the anchor vouch for them.</summary>
public static class PhoneManifestHeads
{
    /// <summary>
    /// The account's head: (true, null) when it has no phone-signed manifest and no pin; (true, head) when the anchor
    /// vouches for the newest stored manifest and the pin, and they agree; (false, null) otherwise, when nothing may be
    /// built on or vouched for (a database put back, a row or pin written into it, a pin without a chain).
    /// </summary>
    public static async Task<(bool Vouched, PhoneManifestHead? Head)> ReadAsync(
        VitalStreamDbContext context,
        ManifestAnchors anchors,
        Guid userId,
        byte[]? storedPin,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(anchors);
        var row = await context.PhoneManifests.OrderByDescending(r => r.Counter).FirstOrDefaultAsync(cancellationToken);
        if (row is null || storedPin is null)
        {
            return (row is null && storedPin is null, null);
        }

        PhoneManifestPin pin;
        try
        {
            pin = PhoneManifestPinCodec.Decode(storedPin);
        }
        catch (CryptographicException)
        {
            return (false, null);
        }

        var anchor = new PhoneAnchor(row.Counter, row.Hash, SHA256.HashData(storedPin), pin.Phone.PhoneId);
        var agrees = pin.UserId == userId && pin.Counter == row.Counter && pin.ManifestHash.AsSpan().SequenceEqual(row.Hash)
            && SHA256.HashData(row.Signed).AsSpan().SequenceEqual(row.Hash);
        return agrees && anchors.CheckPhone(userId, anchor) ? (true, new PhoneManifestHead(row, pin, anchor)) : (false, null);
    }
}
