// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;

namespace VitalStream.Web.Identity;

/// <summary>
/// The account's notice feed: key changes, resets and the like, newest first. Read through a context bound to the
/// session's account, so another account's notice is simply not found.
/// </summary>
public static class NoticeEndpoints
{
    public const int PageSize = 100;

    public static void MapNotices(this RouteGroupBuilder account)
    {
        account.MapGet("/notices", ListAsync);
        account.MapPost("/notices/{id:guid}/read", MarkReadAsync);
    }

    private static async Task<IResult> ListAsync(
        RequestUser user,
        IDbContextFactory<VitalStreamDbContext> contexts,
        CancellationToken cancellationToken)
    {
        if (user.UserId is null)
        {
            return Results.Unauthorized();
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var notices = await context.Notices.AsNoTracking()
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Take(PageSize)
            .ToListAsync(cancellationToken);
        return Results.Ok(notices.Select(n => new NoticeView(
            n.Id,
            n.Kind.ToString(),
            n.Group is { } group ? TypeGroupNames.NameOf(group) : null,
            n.CreatedAt,
            n.ReadAt is not null)));
    }

    private static async Task<IResult> MarkReadAsync(
        Guid id,
        RequestUser user,
        IDbContextFactory<VitalStreamDbContext> contexts,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (user.UserId is null)
        {
            return Results.Unauthorized();
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var now = time.GetUtcNow();
        var marked = await context.Notices
            .Where(n => n.Id == id)
            .ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, n => n.ReadAt ?? now), cancellationToken);
        return marked == 0 ? Results.NotFound() : Results.NoContent();
    }
}
