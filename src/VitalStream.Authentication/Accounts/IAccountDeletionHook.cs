// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Accounts;

/// <summary>Something outside the database that an account deletion must undo too (the Apple grant, say).</summary>
public interface IAccountDeletionHook
{
    /// <summary>Runs inside the deletion's attempt, before its commit; may run again if the attempt is repeated.</summary>
    Task BeforeDeleteAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Runs after the deletion committed.</summary>
    void AfterDelete(Guid userId);
}
