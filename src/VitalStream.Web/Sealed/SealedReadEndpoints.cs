// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.ApiReads;
using VitalStream.Web.Api;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Sealed;

/// <summary>
/// <c>/account/sealed</c>: the API's sealed reads for a browser reader (docs/web-reading.md), with the session cookie and
/// the grant id in <see cref="BrowserGrantFilter.GrantHeader"/> instead of a credential. Answers have the <c>/api/v1</c>
/// shape; the keys are the phone's wraps to the browser key, under the grant id. Each grant has its own row budget.
/// </summary>
public static class SealedReadEndpoints
{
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
        sealedReads.MapGet("/changes", (BrowserCaller caller, IdentityLimiters limiters, ApiSampleReader reader, int? limit, string? cursor, CancellationToken cancellationToken) =>
            SealedReadAnswers.ChangesAsync(Read(caller), Charge(caller, limiters), reader, limit, cursor, cancellationToken));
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
        SealedReadAnswers.SamplesAsync(Read(caller), Charge(caller, limiters), reader, new SampleQuery(type, fromUs, toUs, limit, cursor), cancellationToken);

    private static ApiReadAccess Read(BrowserCaller caller) => caller.Access.Read!;

    private static Func<int, bool> Charge(BrowserCaller caller, IdentityLimiters limiters) =>
        cost => limiters.CredentialRows.TryAcquire(["browser-grant:" + caller.Access.Read!.Reader.Id.ToString("N")], cost);
}
