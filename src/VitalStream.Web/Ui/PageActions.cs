// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Web.Limits;

namespace VitalStream.Web.Ui;

/// <summary>
/// How a page's form runs an endpoint handler: behind the per-client budget the JSON routes of <c>/auth</c> and
/// <c>/account</c> put in front of it (<see cref="Limits.ClientBudgetFilter"/>), so a form is never an easier way
/// in. Everything else (limits, queue, validation) is inside the handler.
/// </summary>
public sealed class PageActions(IdentityLimiters limiters)
{
    public async Task<PageOutcome> PostAsync(HttpContext http, Func<Task<IResult>> handler)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(handler);
        return limiters.Auth.TryAcquire(ClientKey.For(http.Connection.RemoteIpAddress))
            ? PageOutcome.From(await handler())
            : new PageOutcome(StatusCodes.Status429TooManyRequests, null);
    }
}
