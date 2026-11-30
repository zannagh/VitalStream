// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Devices;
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

    private static async Task<IResult> SetAsync(
        PushTokenRequest body,
        DeviceCaller caller,
        BoundContextFactory contexts,
        DeviceGrants grants,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (!IsToken(body.Token))
        {
            return Results.UnprocessableEntity();
        }

        // Only a phone that may get writes (active, and in the device grant file with its stored key) registers a token.
        await using var context = contexts.For(caller.UserId);
        var device = await context.Devices.AsNoTracking().Active(time.GetUtcNow()).SingleOrDefaultAsync(d => d.Id == caller.DeviceId, cancellationToken);
        var token = body.Token!.ToLowerInvariant();
        if (device is null || !grants.Allows(device) || !grants.BindPushToken(device.Id, device.UserId, device.PublicKey, token))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        await context.Devices.Where(d => d.Id == caller.DeviceId)
            .ExecuteUpdateAsync(u => u.SetProperty(d => d.PushToken, token), cancellationToken);
        return Results.NoContent();
    }

    // Forgetting a token is always allowed for the phone itself, whatever its state; its grant forgets it too if it can.
    private static async Task<IResult> ClearAsync(DeviceCaller caller, BoundContextFactory contexts, DeviceGrants grants, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(caller.UserId);
        var key = await context.Devices.Where(d => d.Id == caller.DeviceId).Select(d => d.PublicKey).SingleOrDefaultAsync(cancellationToken);
        if (key is not null)
        {
            grants.BindPushToken(caller.DeviceId, caller.UserId, key, null);
        }

        await context.Devices.Where(d => d.Id == caller.DeviceId)
            .ExecuteUpdateAsync(u => u.SetProperty(d => d.PushToken, (string?)null), cancellationToken);
        return Results.NoContent();
    }
}
