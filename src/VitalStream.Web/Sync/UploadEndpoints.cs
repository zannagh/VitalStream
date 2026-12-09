// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Uploads;

namespace VitalStream.Web.Sync;

/// <summary>
/// <c>POST /sync/v1/batches</c> and <c>POST /sync/v1/deletes</c>. A device waiting for its owner's confirmation after a
/// reset, or unpaired, gets 403 for both; the services check that again inside their transaction. A device may have
/// <see cref="DeviceUploadGate.MaxInFlight"/> of them it still waits for (429 beyond). Until the account lock is taken the phone's
/// hang-up cancels the request; after that only stopping the host does, so a started transaction is not cut half way
/// (the phone sends the same batch again and gets the stored result). A lock not granted within
/// <see cref="BatchUploads.LockWait"/> gets 503 with <c>Retry-After</c>.
/// </summary>
public static class UploadEndpoints
{
    private static readonly TimeSpan BusyRetry = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan InFlightRetry = TimeSpan.FromSeconds(1);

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
        DeviceUploadGate gate,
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

        using var lease = gate.TryEnter(caller.DeviceId, http.RequestAborted);
        if (lease is null)
        {
            return RetryLater(http, StatusCodes.Status429TooManyRequests, InFlightRetry);
        }

        var result = await uploads.UploadAsync(caller.UserId, caller.DeviceId, body, http.RequestAborted, lifetime.ApplicationStopping);
        return result.Outcome switch
        {
            UploadOutcome.Stored => Results.Ok(new UploadView(result.Accepted, result.Rejected ?? [], result.Resealed)),
            UploadOutcome.ContextOff => Results.StatusCode(StatusCodes.Status423Locked),
            UploadOutcome.SummariesRefused => Results.UnprocessableEntity(),
            UploadOutcome.NotAllowed => Results.StatusCode(StatusCodes.Status403Forbidden),
            UploadOutcome.Unanchored => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
            UploadOutcome.Busy => RetryLater(http, StatusCodes.Status503ServiceUnavailable, BusyRetry),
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

    private static async Task<IResult> DeleteAsync(
        DeleteRequest body,
        DeviceCaller caller,
        DeviceDeletes deletes,
        HttpContext http,
        DeviceUploadGate gate,
        IHostApplicationLifetime lifetime)
    {
        if (caller.NeedsReconfirm)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (body.Uuids is not { Count: > 0 and <= DeviceDeletes.MaxPerRequest } uuids)
        {
            return Results.UnprocessableEntity();
        }

        using var lease = gate.TryEnter(caller.DeviceId, http.RequestAborted);
        if (lease is null)
        {
            return RetryLater(http, StatusCodes.Status429TooManyRequests, InFlightRetry);
        }

        return await deletes.RequestAsync(caller.UserId, caller.DeviceId, uuids, http.RequestAborted, lifetime.ApplicationStopping) switch
        {
            null => Results.StatusCode(StatusCodes.Status403Forbidden),
            { Busy: true } => RetryLater(http, StatusCodes.Status503ServiceUnavailable, BusyRetry),
            var result => Results.Ok(result),
        };
    }
}
