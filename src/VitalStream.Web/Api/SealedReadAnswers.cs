// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.ApiReads;
using VitalStream.Core.Data;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Web.Api;

/// <summary>
/// The sealed reads both <c>/api/v1</c> (an API credential) and <c>/account/sealed</c> (a browser reader) answer, in one
/// shape: records as stored with the reader's wraps, the server opens none. Each read is charged first through
/// <c>charge</c>: a page its requested size, a single sample what the largest row costs, the type list and sync status a
/// fixed amount; a page then holds only as much ciphertext as that pays for (<see cref="ApiReadLimits.RowUnits"/>).
/// Problem titles are fixed texts; nothing the client sent is echoed.
/// </summary>
internal static class SealedReadAnswers
{
    public static async Task<IResult> TypesAsync(ApiReadAccess access, Func<int, bool> charge, SampleCatalog catalog, CancellationToken cancellationToken) =>
        charge(ApiReadLimits.CatalogCost) ? Results.Ok(await catalog.TypesAsync(access, cancellationToken)) : TooMany();

    public static async Task<IResult> SyncStatusAsync(ApiReadAccess access, Func<int, bool> charge, SampleCatalog catalog, CancellationToken cancellationToken) =>
        charge(ApiReadLimits.CatalogCost) ? Results.Ok(await catalog.SyncStatusAsync(access, cancellationToken)) : TooMany();

    public static async Task<IResult> SamplesAsync(
        ApiReadAccess access, Func<int, bool> charge, ApiSampleReader reader, SampleQuery query, CancellationToken cancellationToken)
    {
        var size = query.Limit ?? ApiReadLimits.DefaultPageSize;
        var range = new SampleRange(query.Type, query.FromUs ?? long.MinValue, query.ToUs ?? long.MaxValue);
        if (!Vs1TypeGroups.TryGetGroup(query.Type, out var groupName) || range.FromUs >= range.ToUs || !IsPageSize(size))
        {
            return Bad("Unknown type, empty range or page size out of range.");
        }

        var group = TypeGroupNames.Parse(groupName);
        if (!access.CanRead(group))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!charge(ApiReadLimits.PageCost(size)))
        {
            return TooMany();
        }

        return await reader.PageAsync(access, group, range, query.Cursor, size, cancellationToken) switch
        {
            null => Bad("The cursor is not valid for this credential and query."),
            { ContextOff: true } => ContextOff(),
            var read => Results.Ok(read.Value),
        };
    }

    public static async Task<IResult> SampleAsync(ApiReadAccess access, Func<int, bool> charge, ApiSampleReader reader, Guid uuid, CancellationToken cancellationToken)
    {
        if (!charge(ApiReadLimits.MaxRowUnits))
        {
            return TooMany();
        }

        return await reader.FindAsync(access, uuid, cancellationToken) switch
        {
            { ContextOff: true } => ContextOff(),
            { Value: { } sample } => Results.Ok(sample),
            _ => Results.NotFound(),
        };
    }

    public static async Task<IResult> ChangesAsync(
        ApiReadAccess access, Func<int, bool> charge, ApiSampleReader reader, int? limit, string? cursor, CancellationToken cancellationToken)
    {
        var size = limit ?? ApiReadLimits.DefaultPageSize;
        if (!IsPageSize(size))
        {
            return Bad("Page size out of range.");
        }

        if (!charge(ApiReadLimits.PageCost(size)))
        {
            return TooMany();
        }

        var read = await reader.ChangesAsync(access, cursor, size, cancellationToken);
        return read switch
        {
            { Page: { } page } => Results.Ok(page),
            { CursorExpired: true } => Results.Problem(title: "The cursor has expired; start again without one.", statusCode: StatusCodes.Status410Gone),
            _ => Bad("The cursor is not valid for this credential."),
        };
    }

    private static bool IsPageSize(int size) => size is >= 1 and <= ApiReadLimits.MaxPageSize;

    private static IResult Bad(string title) => Results.Problem(title: title, statusCode: StatusCodes.Status400BadRequest);

    // A location or device read while the owner has context data off (or it is not vouched for), as uploads answer.
    private static IResult ContextOff() => Results.Problem(title: "Context data is off for this account.", statusCode: StatusCodes.Status423Locked);

    private static IResult TooMany() => Results.StatusCode(StatusCodes.Status429TooManyRequests);
}
