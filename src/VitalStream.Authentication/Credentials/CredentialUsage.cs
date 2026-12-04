// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Records an accepted request: <c>last_used_at</c> (written at most once per <see cref="CredentialPolicy.LastUsedResolution"/>)
/// and the network it came from. A network the credential was not used from before, its first use included, raises a
/// notice; the account lock makes the check and the notice one step, so parallel first requests raise one. A row that
/// has become unreadable (or gone) since it was authenticated is no valid key any more.
/// </summary>
public sealed class CredentialUsage(BoundContextFactory contexts, TimeProvider time, UnreadableKeyLog unreadable)
{
    /// <summary>False when the key's row can no longer be read, so the request is refused.</summary>
    public async Task<bool> RecordAsync(ApiCredential seen, string network, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seen);
        var now = time.GetUtcNow();
        if (seen.KnownNetworks.Contains(network, StringComparer.Ordinal))
        {
            if (seen.LastUsedAt is null || now - seen.LastUsedAt >= CredentialPolicy.LastUsedResolution)
            {
                await using var context = contexts.For(seen.UserId);
                await context.ApiCredentials.Where(c => c.Id == seen.Id)
                    .ExecuteUpdateAsync(u => u.SetProperty(c => c.LastUsedAt, now), cancellationToken);
            }

            return true;
        }

        try
        {
            return await RecordNewNetworkAsync(seen, network, now, cancellationToken);
        }
        catch (Exception exception) when (ReadableCredentials.IsUnreadable(exception))
        {
            unreadable.Refused(seen.Id, exception.GetType().FullName ?? "unknown");
            return false;
        }
    }

    private async Task<bool> RecordNewNetworkAsync(ApiCredential seen, string network, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(seen.UserId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(seen.UserId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, seen.UserId, cancellationToken);
            if (await context.ApiCredentials.SingleOrDefaultAsync(c => c.Id == seen.Id, cancellationToken) is not { } credential)
            {
                return false;
            }

            credential.LastUsedAt = now;
            if (!credential.KnownNetworks.Contains(network, StringComparer.Ordinal))
            {
                credential.KnownNetworks = [.. credential.KnownNetworks.TakeLast(CredentialPolicy.MaxKnownNetworks - 1), network];
                context.Notices.Add(NoticeRows.New(seen.UserId, NoticeKind.CredentialNewNetwork, now, credentialId: seen.Id));
            }

            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }
}
