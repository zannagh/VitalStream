// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Every row of one account, for its deletion. The context's filter binds each bulk statement to the account; the
/// tables go in foreign-key order, the account row last, so no cascade (and no counting trigger) ever runs against an
/// account row that is already gone. A table added later must be added to <see cref="Tables"/> too (a test compares it
/// with the model).
/// </summary>
internal static class AccountRows
{
    /// <summary>Every table but the account's own, in the order they are emptied, with the entity each holds.</summary>
    internal static readonly IReadOnlyList<(Type Entity, Func<VitalStreamDbContext, CancellationToken, Task<int>> Delete)> Tables =
    [
        Of(c => c.PendingDeletes),
        Of(c => c.WriteQueue),
        Of(c => c.UploadBatches),
        Of(c => c.HistoryRetirements),
        Of(c => c.Samples),
        Of(c => c.UploadDays),
        Of(c => c.DataKeys),
        Of(c => c.Notices),
        Of(c => c.KeyWraps),
        Of(c => c.GroupKeys),
        Of(c => c.WebhookUsages),
        Of(c => c.WebhookDeliveries),
        Of(c => c.Webhooks),
        Of(c => c.CredentialGrantWraps),
        Of(c => c.CredentialGrants),
        Of(c => c.ApiCredentials),
        Of(c => c.BrowserGrantWraps),
        Of(c => c.BrowserGrants),
        Of(c => c.BrowserReaderRequests),
        Of(c => c.PhoneRecoveries),
        Of(c => c.PhoneKitRenewals),
        Of(c => c.PhoneKeySeals),
        Of(c => c.PhoneManifests),
        Of(c => c.Devices),
        Of(c => c.OneTimeTokens),
        Of(c => c.Sessions),
        Of(c => c.Passkeys),
        Of(c => c.AppleAccounts),
    ];

    public static async Task DeleteAllAsync(VitalStreamDbContext context, Guid userId, CancellationToken cancellationToken)
    {
        foreach (var (_, delete) in Tables)
        {
            await delete(context, cancellationToken);
        }

        await context.Users.Where(u => u.Id == userId).ExecuteDeleteAsync(cancellationToken);
    }

    private static (Type Entity, Func<VitalStreamDbContext, CancellationToken, Task<int>> Delete) Of<T>(Func<VitalStreamDbContext, IQueryable<T>> rows)
        where T : class =>
        (typeof(T), (context, cancellationToken) => rows(context).ExecuteDeleteAsync(cancellationToken));
}
