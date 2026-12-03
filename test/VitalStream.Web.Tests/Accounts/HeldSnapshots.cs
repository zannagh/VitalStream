// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>Holds each snapshot transaction until it is cancelled, so a deadline always comes first.</summary>
internal sealed class HeldSnapshots : DbTransactionInterceptor
{
    public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
    {
        if (eventData.IsolationLevel == IsolationLevel.RepeatableRead)
        {
            await Task.Delay(TimeSpan.FromSeconds(60), cancellationToken);
        }

        return result;
    }
}
