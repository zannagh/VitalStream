// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Export;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Identity;

/// <summary>
/// <c>POST /account/export</c>: the account's data as a ZIP download (<see cref="AccountExport"/>). It needs the
/// passphrase typed within 10 minutes, like every other sensitive action, although the server decrypts nothing for it:
/// the file holds the account's metadata and its recovery wrap. One export per account runs at a time (409 otherwise).
/// </summary>
public static class ExportEndpoints
{
    public const string FileName = "vitalstream-export.zip";

    public static void MapExport(this RouteGroupBuilder account) =>
        account.MapPost("/export", ExportAsync).RequireRecentPassphrase();

    private static async Task<IResult> ExportAsync(RequestUser user, AccountExport export, HttpContext http, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        if (!AccountExport.TryBegin(userId))
        {
            return Results.Conflict();
        }

        try
        {
            http.Response.ContentType = "application/zip";
            http.Response.Headers.ContentDisposition = $"attachment; filename=\"{FileName}\"";
            http.Response.Headers.CacheControl = "no-store";
            await export.WriteAsync(userId, http.Response.Body, cancellationToken);
            return Results.Empty;
        }
        finally
        {
            AccountExport.End(userId);
        }
    }
}
