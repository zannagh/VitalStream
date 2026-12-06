// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.ApiReads;
using VitalStream.Contracts.Api;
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

    private static Task<IResult> TypesAsync(ApiCaller caller, IdentityLimiters limiters, SampleCatalog catalog, CancellationToken cancellationToken) =>
        SealedReadAnswers.TypesAsync(caller.Access, Charge(caller, limiters), catalog, cancellationToken);

    private static Task<IResult> SyncStatusAsync(ApiCaller caller, IdentityLimiters limiters, SampleCatalog catalog, CancellationToken cancellationToken) =>
        SealedReadAnswers.SyncStatusAsync(caller.Access, Charge(caller, limiters), catalog, cancellationToken);

    /// <summary>Samples of one type overlapping [fromUs, toUs) in microseconds UTC, by start time.</summary>
    private static Task<IResult> SamplesAsync(
        ApiCaller caller,
        IdentityLimiters limiters,
        ApiSampleReader reader,
        string type,
        long? fromUs,
        long? toUs,
        int? limit,
        string? cursor,
        CancellationToken cancellationToken) =>
        SealedReadAnswers.SamplesAsync(caller.Access, Charge(caller, limiters), reader, new SampleQuery(type, fromUs, toUs, limit, cursor), cancellationToken);

    /// <summary>One sample; 404 also when it belongs to a group the credential cannot read, or to another account.</summary>
    private static Task<IResult> SampleAsync(ApiCaller caller, IdentityLimiters limiters, ApiSampleReader reader, Guid uuid, CancellationToken cancellationToken) =>
        SealedReadAnswers.SampleAsync(caller.Access, Charge(caller, limiters), reader, uuid, cancellationToken);

    /// <summary>Changes since the cursor (from the start without one), oldest first.</summary>
    private static Task<IResult> ChangesAsync(ApiCaller caller, IdentityLimiters limiters, ApiSampleReader reader, int? limit, string? cursor, CancellationToken cancellationToken) =>
        SealedReadAnswers.ChangesAsync(caller.Access, Charge(caller, limiters), reader, limit, cursor, cancellationToken);

    private static Func<int, bool> Charge(ApiCaller caller, IdentityLimiters limiters) =>
        cost => limiters.CredentialRows.TryAcquire(IdentityLimiters.CredentialKey(caller.Credential.Id), cost);
}
