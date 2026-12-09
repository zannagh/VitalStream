// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Uploads;

namespace VitalStream.Web.Sync;

/// <summary>
/// The history re-sync of an account whose phone holds the keys (docs/phone-keys.md, S3), for the pinned phone:
/// <c>GET /sync/v1/history</c> gives each listed group's epoch and its live samples under older epochs;
/// <c>POST /sync/v1/history/retire</c> retires a group's older samples on the phone's signed word. 404 for an account
/// whose server holds the keys; 503 without <c>Retry-After</c> when the stored manifest is not the vouched one.
/// </summary>
public static class HistoryEndpoints
{
    public static void MapHistory(this RouteGroupBuilder device)
    {
        device.MapGet("/history", StatusAsync);
        device.MapPost("/history/retire", RetireAsync);
    }

    private static async Task<IResult> StatusAsync(DeviceCaller caller, PhoneHistory history, CancellationToken cancellationToken)
    {
        if (caller.NeedsReconfirm)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return await history.StatusAsync(caller.UserId, cancellationToken) is { } groups ? Results.Ok(new { groups }) : Results.NotFound();
    }

    private static async Task<IResult> RetireAsync(
        HistoryRetireRequest? body, DeviceCaller caller, PhoneHistory history, CancellationToken cancellationToken)
    {
        if (caller.NeedsReconfirm)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (body is not { Group: not null, Signature.Length: 64 } || body.GroupEpoch < 1)
        {
            return Results.UnprocessableEntity();
        }

        var (outcome, retired) = await history.RetireAsync(caller.UserId, caller.DeviceId, body, cancellationToken);
        return outcome switch
        {
            HistoryOutcome.Retired => Results.Ok(new { retired }),
            HistoryOutcome.NotPhoneAccount => Results.NotFound(),
            HistoryOutcome.Unanchored => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
            HistoryOutcome.NotAllowed => Results.StatusCode(StatusCodes.Status403Forbidden),
            HistoryOutcome.StaleEpoch => Results.Conflict(),
            _ => Results.UnprocessableEntity(),
        };
    }
}
