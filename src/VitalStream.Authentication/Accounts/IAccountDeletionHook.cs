// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Accounts;

/// <summary>Something outside the database that an account deletion must undo too (the Apple grant, say).</summary>
public interface IAccountDeletionHook
{
    /// <summary>
    /// Runs once the deletion is due, before its transaction opens (never while the account row is locked). It may run
    /// again for the same account (a failed attempt), so it must be repeat-safe.
    /// </summary>
    Task BeforeDeleteAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Runs after the deletion committed, also when that is only found out later by reconciling a lost reply.</summary>
    void AfterDelete(Guid userId, DateTimeOffset now);

    /// <summary>Runs every worker tick: work left over from earlier deletions.</summary>
    Task RetryAsync(DateTimeOffset now, CancellationToken cancellationToken);
}
