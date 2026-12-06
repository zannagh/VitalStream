// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Devices;
using VitalStream.Crypto.ReaderGrants;

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>
/// A browser's approval requests (docs/web-reading.md), for accounts whose phone holds the keys only. A request keeps the
/// browser's public key and the SHA-256 of the QR's secret for <see cref="BrowserReaderPolicy.RequestLifetime"/>; at most
/// <see cref="BrowserReaderPolicy.MaxOpenRequests"/> wait at once. Requests older than a day are removed when a new one comes.
/// </summary>
public sealed class BrowserReaderRequests(BoundContextFactory contexts, TimeProvider time)
{
    private static readonly TimeSpan Kept = TimeSpan.FromDays(1);

    public async Task<BrowserRequestResult> CreateAsync(Guid userId, byte[]? publicKey, byte[]? secretHash, CancellationToken cancellationToken)
    {
        if (publicKey is not { Length: BrowserGrant.ReceiverKeySize } || !DeviceKeys.IsAcceptable(publicKey)
            || secretHash is not { Length: SHA256.HashSizeInBytes })
        {
            return new BrowserRequestResult(BrowserRequestOutcome.BadRequest);
        }

        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            if (await AccountLock.TakeAsync(context, userId, cancellationToken) is null || !await IsPhoneAccountAsync(context, cancellationToken))
            {
                return new BrowserRequestResult(BrowserRequestOutcome.NotPhoneAccount);
            }

            var now = time.GetUtcNow();
            await context.BrowserReaderRequests.Where(r => r.ExpiresAt < now - Kept).ExecuteDeleteAsync(cancellationToken);
            if (await context.BrowserReaderRequests.CountAsync(r => r.GrantId == null && r.ExpiresAt > now, cancellationToken) >= BrowserReaderPolicy.MaxOpenRequests)
            {
                return new BrowserRequestResult(BrowserRequestOutcome.TooMany);
            }

            var request = new BrowserReaderRequest
            {
                Id = Guid.NewGuid(), UserId = userId, PublicKey = publicKey, SecretHash = secretHash,
                CreatedAt = now, ExpiresAt = now + BrowserReaderPolicy.RequestLifetime,
            };
            context.BrowserReaderRequests.Add(request);
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new BrowserRequestResult(BrowserRequestOutcome.Created, request.Id, request.ExpiresAt);
        });
    }

    /// <summary>Where the account's request stands; <see cref="BrowserRequestStatus.Unknown"/> for another account's or none.</summary>
    public async Task<BrowserRequestStatus> StatusAsync(Guid userId, Guid requestId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var request = await context.BrowserReaderRequests.AsNoTracking().SingleOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        return request switch
        {
            null => BrowserRequestStatus.Unknown,
            { GrantId: { } grantId } => new BrowserRequestStatus(BrowserRequestState.Granted, grantId, request.ExpiresAt),
            _ when time.GetUtcNow() >= request.ExpiresAt => new BrowserRequestStatus(BrowserRequestState.Expired, null, request.ExpiresAt),
            _ => new BrowserRequestStatus(BrowserRequestState.Pending, null, request.ExpiresAt),
        };
    }

    public override string ToString() => nameof(BrowserReaderRequests);

    /// <summary>Whether the bound account's phone holds its keys: phone authority, and no manifest the server made.</summary>
    internal static Task<bool> IsPhoneAccountAsync(VitalStreamDbContext context, CancellationToken cancellationToken) =>
        context.Users.AnyAsync(u => u.KeyAuthority == KeyAuthority.Phone && u.Manifest == null, cancellationToken);
}
