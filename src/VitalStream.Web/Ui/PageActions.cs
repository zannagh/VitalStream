// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;
using VitalStream.Web.Identity;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Ui;

/// <summary>
/// How a page's form runs an endpoint handler: behind the checks the JSON route puts in front of it, so a form is
/// never an easier way in. Both charge the per-client budget of <c>/auth</c> and <c>/account</c>
/// (<see cref="ClientBudgetFilter"/>); <see cref="StepUpAsync"/> adds the recent-passphrase check
/// (<see cref="RecentPassphraseFilter"/>). Everything else (limits, queue, validation) is inside the handler.
/// </summary>
public sealed class PageActions(RequestUser user, KeyVault vault, IdentityLimiters limiters, PhoneKeyedAccount phoneKeyed, TimeProvider time)
{
    public async Task<PageOutcome> PostAsync(HttpContext http, Func<Task<IResult>> handler)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(handler);
        return limiters.Auth.TryAcquire(ClientKey.For(http.Connection.RemoteIpAddress))
            ? PageOutcome.From(await handler())
            : new PageOutcome(StatusCodes.Status429TooManyRequests, null);
    }

    public Task<PageOutcome> StepUpAsync(HttpContext http, Func<Task<IResult>> handler) =>
        GuardedAsync(http, handler, () => Task.FromResult(RecentPassphraseFilter.Refusal(user, vault)));

    /// <summary>Behind <see cref="OwnerStepUpFilter"/>: the passphrase, or a fresh passkey on a phone-keyed account.</summary>
    public Task<PageOutcome> OwnerStepUpAsync(HttpContext http, Func<Task<IResult>> handler) =>
        GuardedAsync(http, handler, () => OwnerStepUpFilter.RefusalAsync(user, vault, phoneKeyed, time));

    private async Task<PageOutcome> GuardedAsync(HttpContext http, Func<Task<IResult>> handler, Func<Task<IResult?>> stepUp)
    {
        var refusedByStepUp = false;
        var outcome = await PostAsync(
            http,
            async () =>
            {
                if (await stepUp() is not { } refusal)
                {
                    return await handler();
                }

                refusedByStepUp = true;
                return refusal;
            });
        return outcome with { StepUpRequired = refusedByStepUp && outcome.Status == StatusCodes.Status403Forbidden };
    }
}
