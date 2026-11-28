// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using VitalStream.Authentication.Devices;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Sync;

/// <summary>
/// Authenticates a sync request by its <c>Authorization: Bearer vsd_…</c> header and, when the phone sends
/// <see cref="SyncPaths.NextSecretHeader"/> (base64url of the hash of its next secret), proposes that secret. Refusals are
/// charged to the client address and stop it once its window is used up; accepted requests are charged to the device.
/// </summary>
public sealed class DeviceAuthFilter(IdentityLimiters limiters) : IEndpointFilter
{
    private const string Scheme = "Bearer ";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        http.Response.Headers.CacheControl = "no-store";
        var client = ClientKey.For(http.Connection.RemoteIpAddress);
        if (!limiters.DeviceAuthFailures.HasPermit(client))
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        if (!TryReadNextHash(http.Request, out var nextHash))
        {
            return Results.BadRequest();
        }

        var authenticator = http.RequestServices.GetRequiredService<DeviceAuthenticator>();
        var result = await authenticator.AuthenticateAsync(Bearer(http.Request), nextHash, http.RequestAborted);
        switch (result.Outcome)
        {
            case DeviceAuthOutcome.Conflict:
                return Results.Conflict();
            case DeviceAuthOutcome.Refused:
                limiters.DeviceAuthFailures.TryAcquire(client);
                http.Response.Headers.WWWAuthenticate = "Bearer";
                return Results.Unauthorized();
        }

        if (!limiters.DeviceRequests.TryAcquire(IdentityLimiters.DeviceKey(result.DeviceId)))
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        http.RequestServices.GetRequiredService<DeviceCaller>().Set(result);
        return await next(context);
    }

    private static string? Bearer(HttpRequest request)
    {
        var values = request.Headers.Authorization;
        return values.Count == 1 && values[0] is { } value && value.StartsWith(Scheme, StringComparison.Ordinal)
            ? value[Scheme.Length..]
            : null;
    }

    private static bool TryReadNextHash(HttpRequest request, out byte[]? hash)
    {
        hash = null;
        var values = request.Headers[SyncPaths.NextSecretHeader];
        if (values.Count == 0)
        {
            return true;
        }

        var text = values.Count == 1 ? values[0] : null;
        if (text is null || text.Length != Base64Url.GetEncodedLength(DeviceCredential.HashSize) || !Base64Url.IsValid(text))
        {
            return false;
        }

        hash = Base64Url.DecodeFromChars(text);
        return hash.Length == DeviceCredential.HashSize;
    }
}
