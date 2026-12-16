// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Uploads;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Context;

/// <summary>
/// Context data: the location and device groups. Uploads of them are refused while the account's switch
/// (<see cref="ContextSwitch"/>) is off (<see cref="UploadOutcome.ContextOff"/>). Deleting what is stored marks the
/// samples deleted with no undo window, so the purge drops their ciphertext within the hour; it runs under the account
/// lock, like uploads. No route calls it now: the web's switch and delete went with the server-held keys.
/// </summary>
public sealed class ContextData(BoundContextFactory contexts, TimeProvider time)
{
    public static readonly IReadOnlyList<string> Groups = ["location", "device"];

    public static bool IsContextGroup(string? group) => group is "location" or "device";

    /// <summary>Deletes the stored location points and device events. Returns how many there were.</summary>
    public Task<int> DeleteStoredAsync(Guid userId, CancellationToken cancellationToken)
    {
        var pastUndo = time.GetUtcNow() - DeviceDeletes.UndoWindow;
        return RunAsync(userId, context => ContextSamples(context)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.DeletedAt, pastUndo), cancellationToken));
    }

    private static IQueryable<Sample> ContextSamples(VitalStreamDbContext context) =>
        context.Samples.Where(s => (s.Group == TypeGroup.Location || s.Group == TypeGroup.Device) && s.DeletedAt == null);

    private async Task<int> RunAsync(Guid userId, Func<VitalStreamDbContext, Task<int>> change)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync();
            await AccountLock.TakeAsync(context, userId, CancellationToken.None);
            var changed = await change(context);
            await transaction.CommitAsync();
            return changed;
        });
    }
}
