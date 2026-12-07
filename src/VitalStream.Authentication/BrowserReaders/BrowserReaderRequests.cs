// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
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
public sealed class BrowserReaderRequests(BoundContextFactory contexts, InstanceKeys instance, TimeProvider time)
{
    private static readonly TimeSpan Kept = TimeSpan.FromDays(1);

    /// <summary>
    /// A new request for the browser key <paramref name="publicKey"/>, the hash of the QR's secret, and the browser's
    /// <paramref name="authSecret"/>, from which the key its sealed reads are signed with is derived and kept sealed; the
    /// secret itself is not kept.
    /// </summary>
    public async Task<BrowserRequestResult> CreateAsync(
        Guid userId,
        byte[]? publicKey,
        byte[]? secretHash,
        byte[]? authSecret,
        string? userAgent,
        CancellationToken cancellationToken)
    {
        if (publicKey is not { Length: BrowserGrant.ReceiverKeySize } || !DeviceKeys.IsAcceptable(publicKey)
            || secretHash is not { Length: SHA256.HashSizeInBytes } || authSecret is not { Length: ReaderAuthKey.SecretSize })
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

            var id = Guid.NewGuid();
            var authKey = ReaderAuthKey.Derive(authSecret, userId, id);
            var request = new BrowserReaderRequest
            {
                Id = id, UserId = userId, PublicKey = publicKey, SecretHash = secretHash, Browser = BrowserNames.Of(userAgent),
                SealedAuthKey = ReaderAuthKey.Seal(instance.Pepper, userId, id, authKey),
                CreatedAt = now, ExpiresAt = now + BrowserReaderPolicy.RequestLifetime,
            };
            CryptographicOperations.ZeroMemory(authKey);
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

    /// <summary>
    /// The request as the phone checks it before showing it as approvable (docs/web-reading.md): its state, public key,
    /// secret hash, times and which browser asked. Null for an unknown request or an account whose phone does not hold
    /// its keys.
    /// </summary>
    public async Task<BrowserRequestForPhone?> ForPhoneAsync(Guid userId, Guid requestId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        if (!await IsPhoneAccountAsync(context, cancellationToken))
        {
            return null;
        }

        var request = await context.BrowserReaderRequests.AsNoTracking().SingleOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (request is null)
        {
            return null;
        }

        var state = request.GrantId is not null ? BrowserRequestState.Granted
            : time.GetUtcNow() >= request.ExpiresAt ? BrowserRequestState.Expired
            : BrowserRequestState.Pending;
        return new BrowserRequestForPhone(
            request.Id, state.ToString().ToLowerInvariant(), request.PublicKey, request.SecretHash,
            request.CreatedAt.ToUnixTimeMilliseconds(), request.ExpiresAt.ToUnixTimeMilliseconds(), request.Browser ?? BrowserNames.Unknown);
    }

    public override string ToString() => nameof(BrowserReaderRequests);

    /// <summary>Whether the bound account's phone holds its keys: phone authority, and no manifest the server made.</summary>
    internal static Task<bool> IsPhoneAccountAsync(VitalStreamDbContext context, CancellationToken cancellationToken) =>
        context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken);
}
