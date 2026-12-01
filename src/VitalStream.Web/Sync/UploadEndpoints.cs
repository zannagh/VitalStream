// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Uploads;

namespace VitalStream.Web.Sync;

/// <summary>
/// <c>POST /sync/v1/batches</c> and <c>POST /sync/v1/deletes</c>. A device waiting for its owner's confirmation after a
/// reset, or unpaired, gets 403 for both; the services check that again inside their transaction. Both finish their
/// transaction even when the phone hangs up (only stopping the host cancels them): the phone sends the same batch again
/// and gets the stored result, so finishing wastes nothing, while cancelling would abort the transaction half way.
/// </summary>
public static class UploadEndpoints
{
    public static void MapUploads(this RouteGroupBuilder device)
    {
        device.MapPost("/batches", UploadAsync);
        device.MapPost("/deletes", DeleteAsync);
    }

    private static async Task<IResult> UploadAsync(
        BatchUpload body,
        DeviceCaller caller,
        BatchUploads uploads,
        HttpContext http,
        TimeProvider time,
        IHostApplicationLifetime lifetime)
    {
        if (caller.NeedsReconfirm)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!BatchRules.IsWellFormed(body))
        {
            return Results.UnprocessableEntity();
        }

        var result = await uploads.UploadAsync(caller.UserId, caller.DeviceId, body, lifetime.ApplicationStopping);
        return result.Outcome switch
        {
            UploadOutcome.Stored => Results.Ok(new UploadView(result.Accepted, result.Rejected ?? [])),
            UploadOutcome.NotAllowed => Results.StatusCode(StatusCodes.Status403Forbidden),
            UploadOutcome.Unanchored => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
            UploadOutcome.OverDailyBudget => RetryLater(http, StatusCodes.Status429TooManyRequests, UploadBudget.UntilTomorrow(time.GetUtcNow())),
            UploadOutcome.StorageFull => RetryLater(http, StatusCodes.Status413PayloadTooLarge, TimeSpan.FromDays(1)),
            _ => Results.Conflict(),
        };
    }

    private static IResult RetryLater(HttpContext http, int status, TimeSpan after)
    {
        http.Response.Headers.RetryAfter = ((int)Math.Ceiling(after.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Results.StatusCode(status);
    }

    private static async Task<IResult> DeleteAsync(DeleteRequest body, DeviceCaller caller, DeviceDeletes deletes, IHostApplicationLifetime lifetime)
    {
        if (caller.NeedsReconfirm)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (body.Uuids is not { Count: > 0 and <= DeviceDeletes.MaxPerRequest } uuids)
        {
            return Results.UnprocessableEntity();
        }

        return await deletes.RequestAsync(caller.UserId, caller.DeviceId, uuids, lifetime.ApplicationStopping) is { } result
            ? Results.Ok(result)
            : Results.StatusCode(StatusCodes.Status403Forbidden);
    }
}
