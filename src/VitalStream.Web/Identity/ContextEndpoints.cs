// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Context;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Identity;

/// <summary>
/// The owner's switch for context data (location points and device events), and deleting what is stored. All three need
/// the passphrase typed within the last 10 minutes (<see cref="UnlockEndpoints.RequireRecentPassphrase"/>). Refusals are
/// bare statuses.
/// </summary>
public static class ContextEndpoints
{
    public static void MapContextData(this RouteGroupBuilder account)
    {
        account.MapPost("/context/enable", EnableAsync).RequireRecentPassphrase();
        account.MapPost("/context/disable", DisableAsync).RequireRecentPassphrase();
        account.MapPost("/context/delete", DeleteAsync).RequireRecentPassphrase();
    }

    internal static Task<IResult> EnableAsync(RequestUser user, KeyManifestUpdates manifests, CancellationToken cancellationToken) =>
        SetAsync(user, manifests, true, cancellationToken);

    internal static Task<IResult> DisableAsync(RequestUser user, KeyManifestUpdates manifests, CancellationToken cancellationToken) =>
        SetAsync(user, manifests, false, cancellationToken);

    internal static async Task<IResult> DeleteAsync(RequestUser user, ContextData context, CancellationToken cancellationToken) =>
        Results.Ok(new ContextDeleted(await context.DeleteStoredAsync(user.UserId!.Value, cancellationToken)));

    private static async Task<IResult> SetAsync(RequestUser user, KeyManifestUpdates manifests, bool enabled, CancellationToken cancellationToken) =>
        await manifests.SetContextDataAsync(user.UserId!.Value, user.SessionId!.Value, enabled, cancellationToken)
            ? Results.NoContent()
            : Results.Conflict();
}
