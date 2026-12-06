// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.ApiReads;
using VitalStream.Web.Api;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Sealed;

/// <summary>
/// <c>/account/sealed</c>: the API's sealed reads for a browser reader (docs/web-reading.md), with the session cookie and
/// the grant id in <see cref="BrowserGrantFilter.GrantHeader"/> instead of a credential. Answers have the <c>/api/v1</c>
/// shape; the keys are the phone's wraps to the browser key, under the grant id. Each grant has its own row budget. A
/// sample page must name its range, at most <see cref="MaxRangeUs"/> long. The change feed is not served to browsers: no
/// page needs it (docs/web-reading.md).
/// </summary>
public static class SealedReadEndpoints
{
    /// <summary>The longest range of one sample page for a browser reader: 31 days.</summary>
    public const long MaxRangeUs = 31L * 24 * 60 * 60 * 1_000_000;

    public static void MapSealedReads(this RouteGroupBuilder account)
    {
        var sealedReads = account.MapGroup("/sealed").AddEndpointFilter<BrowserGrantFilter>();
        sealedReads.MapGet("/grant", (BrowserCaller caller) => Results.Ok(new SealedGrantView(caller.Access.Grant!, caller.Access.Manifest!)));
        sealedReads.MapGet("/types", (BrowserCaller caller, IdentityLimiters limiters, SampleCatalog catalog, CancellationToken cancellationToken) =>
            SealedReadAnswers.TypesAsync(Read(caller), Charge(caller, limiters), catalog, cancellationToken));
        sealedReads.MapGet("/sync-status", (BrowserCaller caller, IdentityLimiters limiters, SampleCatalog catalog, CancellationToken cancellationToken) =>
            SealedReadAnswers.SyncStatusAsync(Read(caller), Charge(caller, limiters), catalog, cancellationToken));
        sealedReads.MapGet("/samples", SamplesAsync);
        sealedReads.MapGet("/samples/{uuid:guid}", (BrowserCaller caller, IdentityLimiters limiters, ApiSampleReader reader, Guid uuid, CancellationToken cancellationToken) =>
            SealedReadAnswers.SampleAsync(Read(caller), Charge(caller, limiters), reader, uuid, cancellationToken));
    }

    private static Task<IResult> SamplesAsync(
        BrowserCaller caller,
        IdentityLimiters limiters,
        ApiSampleReader reader,
        string type,
        long? fromUs,
        long? toUs,
        int? limit,
        string? cursor,
        CancellationToken cancellationToken) =>
        fromUs is { } from && toUs is { } to && to > from && (Int128)to - from <= MaxRangeUs
            ? SealedReadAnswers.SamplesAsync(Read(caller), Charge(caller, limiters), reader, new SampleQuery(type, from, to, limit, cursor), cancellationToken)
            : Task.FromResult(Results.Problem(title: "A range of at most 31 days is needed.", statusCode: StatusCodes.Status400BadRequest));

    private static ApiReadAccess Read(BrowserCaller caller) => caller.Access.Read!;

    private static Func<int, bool> Charge(BrowserCaller caller, IdentityLimiters limiters) =>
        cost => limiters.BrowserGrantRows.TryAcquire(IdentityLimiters.BrowserGrantKey(caller.Access.Read!.Reader.Id), cost);
}
