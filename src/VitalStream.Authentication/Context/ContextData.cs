// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.Uploads;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Context;

/// <summary>
/// Context data: the location and device groups. Uploads of them are refused while the account's switch
/// (<see cref="ContextSwitch"/>) is off (<see cref="UploadOutcome.ContextOff"/>). Deleting what is stored marks the
/// samples deleted with no undo window, so the purge drops their ciphertext within the hour; it runs under the account
/// lock, like uploads. The web has no switch: on an account whose phone holds the keys, its manifest is the switch.
/// </summary>
public sealed class ContextData(BoundContextFactory contexts, ManifestAnchors anchors, TimeProvider time)
{
    public static readonly IReadOnlyList<string> Groups = ["location", "device"];

    public static bool IsContextGroup(string? group) => group is "location" or "device";

    /// <summary>
    /// Whether context data is on for the account (the phone's manifest decides, <see cref="ContextSwitch"/>), and how many
    /// location points and device events it stores.
    /// </summary>
    public async Task<ContextDataState> StateAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var stored = await ContextSamples(context).CountAsync(cancellationToken);
        var state = await ContextSwitch.ReadAsync(context, anchors, userId, cancellationToken);
        return new ContextDataState(state == ContextSwitchState.On, stored);
    }

    /// <summary>
    /// Deletes the stored location points and device events, with a notice to the owner when there were any (a stolen
    /// passkey could otherwise erase them unseen). Returns how many there were.
    /// </summary>
    public Task<int> DeleteStoredAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var pastUndo = now - DeviceDeletes.UndoWindow;
        return RunAsync(userId, async context =>
        {
            var deleted = await ContextSamples(context).ExecuteUpdateAsync(u => u.SetProperty(s => s.DeletedAt, pastUndo), cancellationToken);
            if (deleted > 0)
            {
                context.Notices.Add(NoticeRows.New(userId, NoticeKind.ContextDataDeleted, now));
                await context.SaveChangesAsync(cancellationToken);
            }

            return deleted;
        });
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
