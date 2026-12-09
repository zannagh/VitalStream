// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Writes;
using VitalStream.Contracts.Api;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Writes;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Api;

/// <summary>
/// The writes of <c>/api/v1</c>: <c>POST writes</c> queues a sample for the owner's phone (see <see cref="WriteQueue"/>),
/// <c>DELETE samples/{uuid}</c> queues the deletion of a sample the same credential wrote (any other answers 404),
/// <c>GET writes/{id}</c> shows a write to the credential that made it, if it holds <c>writes:read</c>. Writes never go by
/// what the presented secret opens. Problem titles are fixed texts; nothing the client sent is echoed.
/// </summary>
public static class ApiWriteEndpoints
{
    private const string IdempotencyHeader = "Idempotency-Key";

    public static void MapApiWriteEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapPost("/writes", QueueAsync)
            .Produces<ApiWrite>(StatusCodes.Status202Accepted)
            .Produces<ApiWrite>()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status429TooManyRequests)
            .Produces(StatusCodes.Status503ServiceUnavailable);
        api.MapDelete("/samples/{uuid:guid}", DeleteAsync)
            .Produces<ApiWrite>(StatusCodes.Status202Accepted)
            .Produces<ApiWrite>()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status429TooManyRequests)
            .Produces(StatusCodes.Status503ServiceUnavailable);
        api.MapGet("/writes/{id:guid}", GetAsync)
            .Produces<ApiWrite>()
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> QueueAsync(
        ApiWriteRequest body,
        ApiCaller caller,
        IdentityLimiters limiters,
        WriteQueue queue,
        CancellationToken cancellationToken)
    {
        if (!limiters.CredentialWrites.TryAcquire(IdentityLimiters.CredentialKey(caller.Credential.Id)))
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        if (!WritePolicy.IsIdempotencyKey(body.IdempotencyKey) || body.Type is null || body.StartUs is not { } start
            || body.EndUs is not { } end || body.Value is not { } value)
        {
            return Problem(StatusCodes.Status422UnprocessableEntity, "A field is missing or malformed.");
        }

        var result = await queue.EnqueueAsync(caller.Credential, new WriteRequest(body.IdempotencyKey!, body.Type, start, end, value, body.Unit, body.CycleStart), cancellationToken);
        return ToResult(result);
    }

    /// <summary>
    /// Queues the deletion of a sample this credential wrote. The optional <c>Idempotency-Key</c> header defaults to one
    /// per sample, so a retry returns the same write.
    /// </summary>
    private static async Task<IResult> DeleteAsync(
        Guid uuid,
        HttpRequest request,
        ApiCaller caller,
        IdentityLimiters limiters,
        WriteQueue queue,
        CancellationToken cancellationToken)
    {
        if (!limiters.CredentialWrites.TryAcquire(IdentityLimiters.CredentialKey(caller.Credential.Id)))
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        var header = request.Headers[IdempotencyHeader];
        var key = header.Count == 0 ? "delete:" + uuid.ToString("N") : header.Count == 1 ? header[0] : null;
        if (!WritePolicy.IsIdempotencyKey(key))
        {
            return Problem(StatusCodes.Status422UnprocessableEntity, "The idempotency key is malformed.");
        }

        return ToResult(await queue.EnqueueDeleteAsync(caller.Credential, uuid, key!, cancellationToken));
    }

    private static IResult ToResult(WriteResult result) =>
        result.Outcome switch
        {
            WriteOutcome.Queued => Results.Json(View(result.Write!), statusCode: StatusCodes.Status202Accepted),
            WriteOutcome.Repeated => Results.Ok(View(result.Write!)),
            WriteOutcome.Invalid => Problem(StatusCodes.Status422UnprocessableEntity, "The type cannot be written, or the value, unit, times or cycleStart are not what it takes."),
            WriteOutcome.KeyReused => Problem(StatusCodes.Status409Conflict, "The idempotency key was used for a different write."),
            WriteOutcome.NoDevice => Problem(StatusCodes.Status409Conflict, "No paired phone can apply writes."),
            WriteOutcome.OverBudget or WriteOutcome.TooManyPending => Results.StatusCode(StatusCodes.Status429TooManyRequests),
            WriteOutcome.Unanchored => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
            WriteOutcome.NotFound => Results.NotFound(),
            WriteOutcome.Muted => Problem(StatusCodes.Status403Forbidden, "The owner muted this consumer on the phone."),
            WriteOutcome.Unsigned => Problem(StatusCodes.Status403Forbidden, "The account's keys are on its phone: writes must be signed by the client, which this server does not take yet."),
            _ => Results.StatusCode(StatusCodes.Status403Forbidden),
        };

    private static async Task<IResult> GetAsync(Guid id, ApiCaller caller, BoundContextFactory contexts, CancellationToken cancellationToken)
    {
        var credential = caller.Credential;
        if (!credential.Scopes.Contains(CredentialScopes.WritesRead, StringComparer.Ordinal))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        await using var context = contexts.For(credential.UserId);
        var write = await context.WriteQueue.AsNoTracking()
            .SingleOrDefaultAsync(w => w.Id == id && w.CredentialId == credential.Id, cancellationToken);
        return write is null ? Results.NotFound() : Results.Ok(View(write));
    }

    private static ApiWrite View(QueuedWrite write) => new(
        write.Id,
        WriteSigning.Operation(write.Operation),
        write.Type,
        write.Tier == WriteTier.Restricted ? WriteItemSigner.Restricted : WriteItemSigner.Standard,
        StatusOf(write.Status),
        write.CreatedAt,
        write.ExpiresAt,
        write.AppliedAt,
        write.VerifiedAt is not null,
        write.VerifiedAt is null ? null : write.AppliedSampleUuid);

    private static ApiWriteStatus StatusOf(WriteStatus status) => status switch
    {
        WriteStatus.Pending => ApiWriteStatus.Pending,
        WriteStatus.Leased => ApiWriteStatus.Leased,
        WriteStatus.Applied => ApiWriteStatus.Applied,
        WriteStatus.Rejected => ApiWriteStatus.Rejected,
        _ => ApiWriteStatus.Expired,
    };

    private static IResult Problem(int status, string title) => Results.Problem(title: title, statusCode: status);
}
