// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Data.Common;
using Microsoft.EntityFrameworkCore.Storage;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.PhoneKeys;

/// <summary>
/// The commit of proposed phone-signed manifests (<see cref="ManifestAnchors.ProposePhone"/>). One that throws may have
/// taken effect all the same (its answer lost): then it is one, as the database says. One that did not leaves no proposal
/// behind (<see cref="PhoneProposals"/>) and its exception goes on; if the database cannot be asked, the proposal stays.
/// </summary>
internal static class PhoneManifestCommit
{
    public static async Task RunAsync(
        BoundContextFactory contexts, ManifestAnchors anchors, IDbContextTransaction transaction, Guid userId, PhoneAnchor anchor)
    {
        try
        {
            await transaction.CommitAsync(CancellationToken.None);
        }
        catch
        {
            await transaction.DisposeAsync();
            if (!await TookEffectAsync(contexts, anchors, userId, anchor))
            {
                throw;
            }
        }
    }

    // False also when the database cannot be asked: the next read of the head settles it (ManifestAnchors.CheckPhone).
    private static async Task<bool> TookEffectAsync(BoundContextFactory contexts, ManifestAnchors anchors, Guid userId, PhoneAnchor anchor)
    {
        try
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync();
            await AccountLock.TakeAsync(context, userId, CancellationToken.None);
            var head = await PhoneProposals.EndAsync(context, anchors, userId, CancellationToken.None);
            return head is not null && head.Anchor.Counter == anchor.Counter && head.Anchor.Hash.AsSpan().SequenceEqual(anchor.Hash);
        }
        catch (Exception exception) when (exception is DbException or InvalidOperationException or IOException or TimeoutException)
        {
            return false;
        }
    }
}
