// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Uploads;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Context;

/// <summary>
/// The account-level switch for context data: the location and device groups. It is off for every account until its
/// owner turns it on; while off, uploads of those groups are refused (<see cref="UploadOutcome.ContextOff"/>). Turning
/// it off keeps what is stored until the owner deletes it too; deletion marks the samples deleted with no undo window,
/// so the purge drops their ciphertext within the hour. Both changes run under the account lock, like uploads.
/// </summary>
public sealed class ContextData(BoundContextFactory contexts, TimeProvider time)
{
    public static readonly IReadOnlyList<string> Groups = ["location", "device"];

    public static bool IsContextGroup(string? group) => group is "location" or "device";

    public async Task<ContextDataState> StateAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var enabled = await context.Users.Select(u => u.ContextDataEnabled).SingleAsync(cancellationToken);
        var stored = await ContextSamples(context).CountAsync(cancellationToken);
        return new ContextDataState(enabled, stored);
    }

    public Task SetAsync(Guid userId, bool enabled, CancellationToken cancellationToken) =>
        RunAsync(userId, async context =>
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.ContextDataEnabled, enabled), cancellationToken);
            return 0;
        });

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
