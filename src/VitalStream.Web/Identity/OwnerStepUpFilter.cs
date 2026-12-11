// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Identity;

/// <summary>
/// The step-up for sensitive actions (credentials, webhooks, unpairing, deleting data, export): a passkey sign-in at most
/// 10 minutes old (<see cref="PasskeyStepUp"/>); a sign-in alone is not enough. Otherwise 401 without a session, else
/// 403, and the page asks for a fresh passkey sign-in.
/// </summary>
public sealed class OwnerStepUpFilter : IEndpointFilter
{
    /// <summary>The refusal, or null when the step-up holds. Pages ask the same question (<c>PageActions</c>).</summary>
    public static IResult? Refusal(RequestUser user, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(time);
        if (user.UserId is null || user.SessionId is null)
        {
            return Results.Unauthorized();
        }

        return PasskeyStepUp.IsFresh(user, time.GetUtcNow()) ? null : Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var services = context.HttpContext.RequestServices;
        return Refusal(services.GetRequiredService<RequestUser>(), services.GetRequiredService<TimeProvider>()) is { } refusal
            ? refusal
            : await next(context);
    }
}
