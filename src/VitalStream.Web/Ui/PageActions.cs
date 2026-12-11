// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Sessions;
using VitalStream.Web.Identity;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Ui;

/// <summary>
/// How a page's form runs an endpoint handler: behind the checks the JSON route puts in front of it, so a form is
/// never an easier way in. Both charge the per-client budget of <c>/auth</c> and <c>/account</c>
/// (<see cref="ClientBudgetFilter"/>); <see cref="StepUpAsync"/> adds the owner's step-up
/// (<see cref="OwnerStepUpFilter"/>). Everything else (limits, queue, validation) is inside the handler.
/// </summary>
public sealed class PageActions(RequestUser user, IdentityLimiters limiters, PhoneKeyedAccount phoneKeyed, TimeProvider time)
{
    public async Task<PageOutcome> PostAsync(HttpContext http, Func<Task<IResult>> handler)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(handler);
        return limiters.Auth.TryAcquire(ClientKey.For(http.Connection.RemoteIpAddress))
            ? PageOutcome.From(await handler())
            : new PageOutcome(StatusCodes.Status429TooManyRequests, null);
    }

    /// <summary>As the routes behind <see cref="PhoneKeysFilter"/>: refused for a phone-keyed account, else the step-up.</summary>
    public async Task<PageOutcome> ServerKeysStepUpAsync(HttpContext http, Func<Task<IResult>> handler)
    {
        ArgumentNullException.ThrowIfNull(http);
        return await PhoneKeysFilter.RefusalAsync(phoneKeyed, http.RequestAborted) is not null
            ? new PageOutcome(StatusCodes.Status409Conflict, null) { PhoneKeys = true }
            : await StepUpAsync(http, handler);
    }

    public async Task<PageOutcome> StepUpAsync(HttpContext http, Func<Task<IResult>> handler)
    {
        var refusedByStepUp = false;
        var outcome = await PostAsync(
            http,
            async () =>
            {
                if (OwnerStepUpFilter.Refusal(user, time) is not { } refusal)
                {
                    return await handler();
                }

                refusedByStepUp = true;
                return refusal;
            });
        return outcome with { StepUpRequired = refusedByStepUp && outcome.Status == StatusCodes.Status403Forbidden };
    }
}
