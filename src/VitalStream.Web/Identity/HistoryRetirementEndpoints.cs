// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;
using VitalStream.Authentication.Uploads;
using VitalStream.Web.Sync;

namespace VitalStream.Web.Identity;

/// <summary>
/// The owner's undo of one history retirement (docs/phone-keys.md, S3): <c>POST /account/history/retirements/{id}/restore</c>
/// brings back exactly its samples still within the undo window. It asks what status actions ask (an unlocked session,
/// or on a phone-keyed account a passkey sign-in at most ten minutes old).
/// </summary>
public static class HistoryRetirementEndpoints
{
    public static void MapHistoryRetirements(this RouteGroupBuilder account) =>
        account.MapPost("/history/retirements/{id:guid}/restore", RestoreAsync);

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
