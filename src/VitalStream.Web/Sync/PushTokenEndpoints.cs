// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Push;
using VitalStream.Core.Data;

namespace VitalStream.Web.Sync;

/// <summary>
/// <c>PUT /sync/v1/device/push-token</c> stores the phone's APNs token for silent hints; <c>DELETE</c> forgets it. Mapped
/// only when APNs is enabled; otherwise phones poll and the paths do not exist.
/// </summary>
public static class PushTokenEndpoints
{
    public const int MinLength = 64;

    public const int MaxLength = 200;

    public static void MapPushToken(this RouteGroupBuilder device, IServiceProvider services)
    {
        if (!services.GetRequiredService<IOptions<ApnsOptions>>().Value.Enabled)
        {
            return;
        }

        device.MapPut("/device/push-token", SetAsync);
        device.MapDelete("/device/push-token", ClearAsync);
    }

    public static bool IsToken(string? token) =>
        token is { Length: >= MinLength and <= MaxLength } && token.Length % 2 == 0 && token.All(char.IsAsciiHexDigit);

    private static async Task<IResult> SetAsync(PushTokenRequest body, DeviceCaller caller, BoundContextFactory contexts, CancellationToken cancellationToken)
    {
        if (!IsToken(body.Token))
        {
            return Results.UnprocessableEntity();
        }

        return await StoreAsync(caller, contexts, body.Token!.ToLowerInvariant(), cancellationToken);
    }

    private static Task<IResult> ClearAsync(DeviceCaller caller, BoundContextFactory contexts, CancellationToken cancellationToken) =>
        StoreAsync(caller, contexts, null, cancellationToken);

    private static async Task<IResult> StoreAsync(DeviceCaller caller, BoundContextFactory contexts, string? token, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(caller.UserId);
        var updated = await context.Devices.Where(d => d.Id == caller.DeviceId && d.RevokedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(d => d.PushToken, token), cancellationToken);
        return updated == 1 ? Results.NoContent() : Results.StatusCode(StatusCodes.Status403Forbidden);
    }
}
