// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Uploads;

namespace VitalStream.Web.Sync;

/// <summary>
/// The history re-sync of an account whose phone holds the keys (docs/phone-keys.md, S3), for the pinned phone only:
/// <c>GET /sync/v1/history</c> gives the key epoch and each listed group's epoch, live samples under older epochs and
/// newest change number; <c>POST /sync/v1/history/retire</c> retires a group's older samples on the phone's signed word.
/// 404 for an account whose server holds the keys, 403 for any other device, 503 without <c>Retry-After</c> when the
/// stored manifest is not the vouched one.
/// </summary>
public static class HistoryEndpoints
{
    public static void MapHistory(this RouteGroupBuilder device)
    {
        device.MapGet("/history", StatusAsync);
        device.MapPost("/history/retire", RetireAsync);
    }

    internal static IResult Refusal(HistoryOutcome outcome) => outcome switch
    {
        HistoryOutcome.NotPhoneAccount or HistoryOutcome.NotFound => Results.NotFound(),
        HistoryOutcome.Unanchored => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
        HistoryOutcome.NotAllowed => Results.StatusCode(StatusCodes.Status403Forbidden),
        HistoryOutcome.StaleEpoch => Results.Json(new { reason = "stale_epoch" }, statusCode: StatusCodes.Status409Conflict),
        HistoryOutcome.Changed => Results.Json(new { reason = "changed" }, statusCode: StatusCodes.Status409Conflict),
        HistoryOutcome.Used => Results.Json(new { reason = "used" }, statusCode: StatusCodes.Status409Conflict),
        HistoryOutcome.Expired => Results.Json(new { reason = "expired" }, statusCode: StatusCodes.Status409Conflict),
        HistoryOutcome.Purged => Results.Json(new { reason = "purged" }, statusCode: StatusCodes.Status409Conflict),
        HistoryOutcome.AlreadyRestored => Results.Json(new { reason = "restored" }, statusCode: StatusCodes.Status409Conflict),
        _ => Results.UnprocessableEntity(),
    };

    private static async Task<IResult> StatusAsync(DeviceCaller caller, PhoneHistory history, CancellationToken cancellationToken)
    {
        if (caller.NeedsReconfirm)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var (outcome, status) = await history.StatusAsync(caller.UserId, caller.DeviceId, cancellationToken);
        return status is not null ? Results.Ok(status) : Refusal(outcome);
    }

    private static async Task<IResult> RetireAsync(
        HistoryRetireRequest? body, DeviceCaller caller, PhoneHistory history, CancellationToken cancellationToken)
    {
        if (caller.NeedsReconfirm)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (body is not { Group: not null, Signature.Length: 64 } || body.RetirementId == Guid.Empty || body.GroupEpoch < 1 || body.Count < 0)
        {
            return Results.UnprocessableEntity();
        }

        var (outcome, retired) = await history.RetireAsync(caller.UserId, caller.DeviceId, body, cancellationToken);
        return outcome == HistoryOutcome.Done ? Results.Ok(new { retired }) : Refusal(outcome);
    }
}
