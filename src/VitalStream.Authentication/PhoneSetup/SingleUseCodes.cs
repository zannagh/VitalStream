// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.PhoneSetup;

/// <summary>
/// The codes in the QRs a web page shows for a phone to enrol with: the setup QR (<see cref="TokenPurpose.PhoneSetup"/>)
/// and the recovery QR (<see cref="TokenPurpose.RecoveryDevice"/>). 128 random bits, valid for
/// <see cref="PhoneSetupPolicy.CodeLifetime"/>, single use, stored only as a hash in a row tagged by the server over hash,
/// purpose and owner. A new code ends the account's older unused ones of the same purpose, so only the QR shown last works.
/// </summary>
public sealed class SingleUseCodes(BoundContextFactory contexts, TokenHashes hashes, OneTimeTokenIntegrity tokenRows)
{
    /// <summary>A new code of <paramref name="purpose"/>, saved in the caller's transaction on the account's context.</summary>
    public async Task<IssuedSetupCode> ReplaceAsync(
        VitalStreamDbContext context, TokenPurpose purpose, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await context.OneTimeTokens
            .Where(t => t.Purpose == purpose && t.UsedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UsedAt, now), cancellationToken);

        var code = RandomNumberGenerator.GetBytes(PhoneSetupPolicy.CodeBytes);
        var row = tokenRows.Issue(hashes.Code(Base64Url.EncodeToString(code)), purpose, userId, now + PhoneSetupPolicy.CodeLifetime);
        context.OneTimeTokens.Add(row);
        await context.SaveChangesAsync(cancellationToken);
        return new IssuedSetupCode(code, row.ExpiresAt);
    }

    /// <summary>
    /// The row of <paramref name="code"/> for <paramref name="purpose"/>, with an owner and the server's tag; null otherwise.
    /// A used or expired row is found too: only <see cref="ClaimAsync"/> spends it.
    /// </summary>
    public async Task<OneTimeToken?> FindAsync(string code, TokenPurpose purpose, CancellationToken cancellationToken)
    {
        var codeHash = hashes.Code(code);
        await using var lookup = contexts.For(null);
        var row = await lookup.OneTimeTokens.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(t => t.IdHash == codeHash && t.Purpose == purpose, cancellationToken);

        // Whose phone it becomes is the row's owner: it must carry the server's tag over hash, purpose and owner.
        return row is { UserId: not null } && tokenRows.Verify(row) ? row : null;
    }

    /// <summary>Spends the very row <see cref="FindAsync"/> checked (same hash and tag) if it is unused and unexpired.</summary>
    public static async Task<bool> ClaimAsync(VitalStreamDbContext context, OneTimeToken code, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(code);
        return await context.OneTimeTokens
            .Where(t => t.IdHash == code.IdHash && t.RowMac == code.RowMac && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UsedAt, now), cancellationToken) > 0;
    }

    public override string ToString() => nameof(SingleUseCodes);
}
