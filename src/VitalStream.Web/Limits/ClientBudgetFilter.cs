// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Limits;

/// <summary>
/// Answers 429 once the client has used up its window. Reads by a signed-in user can be exempt: they cannot guess
/// anything, and an open page polling its own sessions must not use up the budget for signing in.
/// </summary>
public sealed class ClientBudgetFilter(ClientLimiter limiter, bool exemptSignedInReads) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var exempt = exemptSignedInReads && HttpMethods.IsGet(http.Request.Method) &&
                     http.RequestServices.GetRequiredService<RequestUser>().UserId is not null;
        if (!exempt && !limiter.TryAcquire(ClientKey.For(http.Connection.RemoteIpAddress)))
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        return await next(context);
    }
}
