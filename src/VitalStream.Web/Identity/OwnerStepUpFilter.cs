// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Identity;

/// <summary>
/// The step-up for making an API reader or a webhook: the passphrase typed within the last 10 minutes, or, on an
/// account whose phone holds the keys (no passphrase), a passkey sign-in at most 10 minutes old. The phone still has to
/// approve what is made there before it reads anything.
/// </summary>
public sealed class OwnerStepUpFilter : IEndpointFilter
{
    /// <summary>The refusal, or null when the step-up holds. Pages ask the same question (<c>PageActions</c>).</summary>
    public static async Task<IResult?> RefusalAsync(RequestUser user, KeyVault vault, PhoneKeyedAccount phoneKeyed, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(phoneKeyed);
        ArgumentNullException.ThrowIfNull(time);
        if (RecentPassphraseFilter.Refusal(user, vault) is not { } refusal)
        {
            return null;
        }

        return user.UserId is not null && await phoneKeyed.IsAsync() && PasskeyStepUp.IsFresh(user, time.GetUtcNow()) ? null : refusal;
    }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var services = context.HttpContext.RequestServices;
        return await RefusalAsync(
            services.GetRequiredService<RequestUser>(),
            services.GetRequiredService<KeyVault>(),
            services.GetRequiredService<PhoneKeyedAccount>(),
            services.GetRequiredService<TimeProvider>()) is { } refusal
            ? refusal
            : await next(context);
    }
}
