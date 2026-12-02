// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Every row of one account, for its deletion. The context's filter binds each bulk statement to the account; the
/// tables go in foreign-key order, the account row last, so no cascade (and no counting trigger) ever runs against an
/// account row that is already gone. A table added later must be added here too (a test fails otherwise).
/// </summary>
internal static class AccountRows
{
    public static async Task DeleteAllAsync(VitalStreamDbContext context, Guid userId, CancellationToken cancellationToken)
    {
        await context.PendingDeletes.ExecuteDeleteAsync(cancellationToken);
        await context.WriteQueue.ExecuteDeleteAsync(cancellationToken);
        await context.UploadBatches.ExecuteDeleteAsync(cancellationToken);
        await context.Samples.ExecuteDeleteAsync(cancellationToken);
        await context.UploadDays.ExecuteDeleteAsync(cancellationToken);
        await context.DataKeys.ExecuteDeleteAsync(cancellationToken);
        await context.Notices.ExecuteDeleteAsync(cancellationToken);
        await context.KeyWraps.ExecuteDeleteAsync(cancellationToken);
        await context.GroupKeys.ExecuteDeleteAsync(cancellationToken);
        await context.WebhookUsages.ExecuteDeleteAsync(cancellationToken);
        await context.WebhookDeliveries.ExecuteDeleteAsync(cancellationToken);
        await context.Webhooks.ExecuteDeleteAsync(cancellationToken);
        await context.ApiCredentials.ExecuteDeleteAsync(cancellationToken);
        await context.Devices.ExecuteDeleteAsync(cancellationToken);
        await context.OneTimeTokens.ExecuteDeleteAsync(cancellationToken);
        await context.Sessions.ExecuteDeleteAsync(cancellationToken);
        await context.Passkeys.ExecuteDeleteAsync(cancellationToken);
        await context.AppleAccounts.ExecuteDeleteAsync(cancellationToken);
        await context.Users.Where(u => u.Id == userId).ExecuteDeleteAsync(cancellationToken);
    }
}
