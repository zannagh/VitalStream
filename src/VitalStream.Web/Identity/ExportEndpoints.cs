// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Export;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Identity;

/// <summary>
/// <c>POST /account/export</c>: the account's data as a ZIP download (<see cref="AccountExport"/>). It needs the
/// owner's step-up (<see cref="OwnerStepUpFilter"/>), like every other sensitive action, although the server decrypts nothing for it:
/// the file holds the account's metadata and its recovery wrap. One export per account runs at a time (409 otherwise),
/// at most <see cref="ExportOptions.DailyExports"/> start per account and UTC day (429), and each ends after
/// <see cref="ExportOptions.Deadline"/>.
/// </summary>
public static class ExportEndpoints
{
    public const string FileName = "vitalstream-export.zip";

    public static void MapExport(this RouteGroupBuilder account) =>
        account.MapPost("/export", ExportAsync).RequireServerKeysAndStepUp();

    private static async Task<IResult> ExportAsync(
        RequestUser user,
        AccountExport export,
        ExportSlots slots,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        switch (slots.TryBegin(userId))
        {
            case ExportStart.Busy:
                return Results.Conflict();
            case ExportStart.DailyLimit:
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        try
        {
            http.Response.ContentType = "application/zip";
            http.Response.Headers.ContentDisposition = $"attachment; filename=\"{FileName}\"";
            http.Response.Headers.CacheControl = "no-store";
            await export.WriteAsync(userId, http.Response.Body, cancellationToken);
            return Results.Empty;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The deadline: the snapshot is already released. Break the download off, so no client takes a cut-off
            // archive for a whole one; before the first byte a plain 503 says the same.
            if (!http.Response.HasStarted)
            {
                http.Response.Headers.ContentDisposition = default;
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            http.Abort();
            return Results.Empty;
        }
        finally
        {
            slots.End(userId);
        }
    }
}
