// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;

namespace VitalStream.Web.Identity;

/// <summary>
/// The account's notice feed: key changes, resets and the like, newest first, and the due times of a pending reset and
/// a requested deletion, which a page shows as a banner whatever was read. Read through a context bound to the session's account, so another
/// account's notice is simply not found. Marking one read needs an unlocked session, so a session that only signed in
/// (a synced passkey elsewhere, say) cannot hide the notices from the owner.
/// </summary>
public static class NoticeEndpoints
{
    public const int PageSize = 100;

    public static void MapNotices(this RouteGroupBuilder account)
    {
        account.MapGet("/notices", ListAsync);
        account.MapPost("/notices/{id:guid}/read", MarkReadAsync);
    }

    /// <summary>
    /// The feed of the account <paramref name="context"/> is bound to; the sync API serves the same one to devices, with
    /// <paramref name="deviceId"/>: the held unpairing only for the phone concerned.
    /// </summary>
    internal static async Task<NoticeFeed> FeedAsync(
        VitalStreamDbContext context, ManifestAnchors anchors, CancellationToken cancellationToken, Guid? deviceId = null)
    {
        var due = await context.Users.Select(u => new { u.Id, u.ResetDueAt }).SingleAsync(cancellationToken);
        var notices = await context.Notices.AsNoTracking()
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Take(PageSize)
            .Select(n => new
            {
                Notice = n,
                Device = context.Devices.Where(d => d.Id == n.DeviceId).Select(d => new { d.Model, d.CreatedAt }).FirstOrDefault(),
                Credential = context.ApiCredentials.Where(c => c.Id == n.CredentialId).Select(c => new { c.Id, c.Name }).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var views = notices.Select(row => new NoticeView(
            row.Notice.Id,
            row.Notice.Kind.ToString(),
            row.Notice.Group is { } group ? TypeGroupNames.NameOf(group) : null,
            row.Device is { } device ? new NoticeDevice(device.Model, device.CreatedAt) : null,
            row.Credential is { } credential ? new NoticeCredential(credential.Id, credential.Name) : null,
            row.Notice.CreatedAt,
            row.Notice.ReadAt is not null));
        var unpair = anchors.PhoneUnpairOf(due.Id) is { } held && (deviceId is null || held.DeviceId == deviceId)
            ? held.RequestedAt + KeyPhoneUnpairs.Wait
            : (DateTimeOffset?)null;
        return new NoticeFeed(due.ResetDueAt, [.. views], anchors.DeleteDueAt(due.Id, AccountDeletion.Delay), unpair);
    }

    internal static async Task<IResult> MarkReadAsync(
        Guid id,
        RequestUser user,
        IDbContextFactory<VitalStreamDbContext> contexts,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (user.UserId is null || user.SessionId is null)
        {
            return Results.Unauthorized();
        }

        if (!StatusStepUp.Allows(user, time))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var now = time.GetUtcNow();
        var marked = await context.Notices
            .Where(n => n.Id == id)
            .ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, n => n.ReadAt ?? now), cancellationToken);
        return marked == 0 ? Results.NotFound() : Results.NoContent();
    }

    private static async Task<IResult> ListAsync(
        RequestUser user,
        IDbContextFactory<VitalStreamDbContext> contexts,
        ManifestAnchors anchors,
        CancellationToken cancellationToken)
    {
        if (user.UserId is null)
        {
            return Results.Unauthorized();
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return Results.Ok(await FeedAsync(context, anchors, cancellationToken));
    }
}
