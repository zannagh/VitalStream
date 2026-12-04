// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.ApiReads;
using VitalStream.Contracts.Api;
using VitalStream.Core.Data;
using VitalStream.Crypto.TypeGroups;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Api;

/// <summary>
/// The data reads of <c>/api/v1</c>. Each one goes by the groups wrapped for the credential (see
/// <see cref="ApiCaller.Access"/>) and returns records sealed, as stored, with the wrapped keys: the server opens none. Before reading, a request is charged
/// against the credential's row budget: a page its requested size (at least what the largest row costs), a single
/// sample what the largest row costs, the type list and sync status a fixed amount. A page then holds only as much
/// ciphertext as that charge pays for (<see cref="ApiReadLimits.RowUnits"/>).
/// Problem titles are fixed texts; nothing the client sent is echoed.
/// </summary>
public static class ApiReadEndpoints
{
    public static void MapApiReadEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet("/types", TypesAsync).Produces<ApiTypeList>().Produces(StatusCodes.Status429TooManyRequests);
        api.MapGet("/sync-status", SyncStatusAsync).Produces<ApiSyncStatus>().Produces(StatusCodes.Status429TooManyRequests);
        api.MapGet("/samples", SamplesAsync)
            .Produces<ApiSamplePage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status423Locked)
            .Produces(StatusCodes.Status429TooManyRequests);
        api.MapGet("/samples/{uuid:guid}", SampleAsync)
            .Produces<ApiSealedSample>()
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status423Locked)
            .Produces(StatusCodes.Status429TooManyRequests);
        api.MapGet("/changes", ChangesAsync)
            .Produces<ApiChangePage>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status410Gone)
            .Produces(StatusCodes.Status429TooManyRequests);
    }

    private static async Task<IResult> TypesAsync(ApiCaller caller, IdentityLimiters limiters, SampleCatalog catalog, CancellationToken cancellationToken) =>
        Charge(caller, limiters, ApiReadLimits.CatalogCost) ? Results.Ok(await catalog.TypesAsync(caller.Access, cancellationToken)) : TooMany();

    private static async Task<IResult> SyncStatusAsync(ApiCaller caller, IdentityLimiters limiters, SampleCatalog catalog, CancellationToken cancellationToken) =>
        Charge(caller, limiters, ApiReadLimits.CatalogCost) ? Results.Ok(await catalog.SyncStatusAsync(caller.Access, cancellationToken)) : TooMany();

    /// <summary>Samples of one type overlapping [fromUs, toUs) in microseconds UTC, by start time.</summary>
    private static async Task<IResult> SamplesAsync(
        ApiCaller caller,
        IdentityLimiters limiters,
        ApiSampleReader reader,
        string type,
        long? fromUs,
        long? toUs,
        int? limit,
        string? cursor,
        CancellationToken cancellationToken)
    {
        var size = limit ?? ApiReadLimits.DefaultPageSize;
        var range = new SampleRange(type, fromUs ?? long.MinValue, toUs ?? long.MaxValue);
        if (!Vs1TypeGroups.TryGetGroup(type, out var groupName) || range.FromUs >= range.ToUs || !IsPageSize(size))
        {
            return Bad("Unknown type, empty range or page size out of range.");
        }

        var access = caller.Access;
        var group = TypeGroupNames.Parse(groupName);
        if (!access.CanRead(group))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!Charge(caller, limiters, ApiReadLimits.PageCost(size)))
        {
            return TooMany();
        }

        return await reader.PageAsync(access, group, range, cursor, size, cancellationToken) switch
        {
            null => Bad("The cursor is not valid for this credential and query."),
            { ContextOff: true } => ContextOff(),
            var read => Results.Ok(read.Value),
        };
    }

    /// <summary>One sample; 404 also when it belongs to a group the credential cannot read, or to another account.</summary>
    private static async Task<IResult> SampleAsync(ApiCaller caller, IdentityLimiters limiters, ApiSampleReader reader, Guid uuid, CancellationToken cancellationToken)
    {
        if (!Charge(caller, limiters, ApiReadLimits.MaxRowUnits))
        {
            return TooMany();
        }

        return await reader.FindAsync(caller.Access, uuid, cancellationToken) switch
        {
            { ContextOff: true } => ContextOff(),
            { Value: { } sample } => Results.Ok(sample),
            _ => Results.NotFound(),
        };
    }

    /// <summary>Changes since the cursor (from the start without one), oldest first.</summary>
    private static async Task<IResult> ChangesAsync(ApiCaller caller, IdentityLimiters limiters, ApiSampleReader reader, int? limit, string? cursor, CancellationToken cancellationToken)
    {
        var size = limit ?? ApiReadLimits.DefaultPageSize;
        if (!IsPageSize(size))
        {
            return Bad("Page size out of range.");
        }

        if (!Charge(caller, limiters, ApiReadLimits.PageCost(size)))
        {
            return TooMany();
        }

        var read = await reader.ChangesAsync(caller.Access, cursor, size, cancellationToken);
        return read switch
        {
            { Page: { } page } => Results.Ok(page),
            { CursorExpired: true } => Results.Problem(title: "The cursor has expired; start again without one.", statusCode: StatusCodes.Status410Gone),
            _ => Bad("The cursor is not valid for this credential."),
        };
    }

    private static bool IsPageSize(int size) => size is >= 1 and <= ApiReadLimits.MaxPageSize;

    private static bool Charge(ApiCaller caller, IdentityLimiters limiters, int cost) =>
        limiters.CredentialRows.TryAcquire(IdentityLimiters.CredentialKey(caller.Credential.Id), cost);

    private static IResult Bad(string title) => Results.Problem(title: title, statusCode: StatusCodes.Status400BadRequest);

    // A location or device read while the owner has context data off (or it is not vouched for), as uploads answer.
    private static IResult ContextOff() => Results.Problem(title: "Context data is off for this account.", statusCode: StatusCodes.Status423Locked);

    private static IResult TooMany() => Results.StatusCode(StatusCodes.Status429TooManyRequests);
}
