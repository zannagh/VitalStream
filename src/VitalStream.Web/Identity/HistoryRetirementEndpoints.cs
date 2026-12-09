// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;
using VitalStream.Authentication.Uploads;
using VitalStream.Web.Sync;

namespace VitalStream.Web.Identity;

/// <summary>
/// The owner's undo of a history retirement (docs/phone-keys.md, S3): <c>GET /account/history/retirements</c> lists those
/// still within the undo window, and <c>POST /account/history/retirements/{id}/restore</c> brings back exactly one's
/// samples, all or none (409 <c>expired</c>, <c>purged</c> or <c>restored</c> otherwise). The restore asks what status
/// actions ask (an unlocked session, or on a phone-keyed account a passkey sign-in at most ten minutes old).
/// </summary>
public static class HistoryRetirementEndpoints
{
    public static void MapHistoryRetirements(this RouteGroupBuilder account)
    {
        account.MapGet("/history/retirements", ListAsync);
        account.MapPost("/history/retirements/{id:guid}/restore", RestoreAsync);
    }

    internal static async Task<IResult> ListAsync(RequestUser user, PhoneHistory history, CancellationToken cancellationToken) =>
        user.UserId is { } userId ? Results.Ok(new { retirements = await history.RecentAsync(userId, cancellationToken) }) : Results.Unauthorized();

    internal static async Task<IResult> RestoreAsync(
        Guid id, RequestUser user, KeyVault vault, PhoneKeyedAccount phoneKeyed, PhoneHistory history, TimeProvider time, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        if (!await StatusStepUp.AllowsAsync(user, vault, phoneKeyed, time))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var (outcome, restored) = await history.RestoreAsync(userId, id, cancellationToken);
        return outcome == HistoryOutcome.Done ? Results.Ok(new { restored }) : HistoryEndpoints.Refusal(outcome);
    }
}
