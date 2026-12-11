// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.BrowserReaders;

namespace VitalStream.Web.Identity;

/// <summary>
/// Refuses what needs the server's keys or a server-keyed account (unpairing, discarding, the context switches, export,
/// a webhook's new secret and resume, linking Apple) for an account whose phone holds the keys:
/// <c>409 {"reason":"phone_keys"}</c> (<see cref="PhoneKeysRefusal"/>), whatever the step-up.
/// </summary>
public sealed class PhoneKeysFilter : IEndpointFilter
{
    /// <summary>The refusal, or null when the account's keys are not on its phone. Pages ask the same (<c>PageActions</c>).</summary>
    public static async Task<IResult?> RefusalAsync(PhoneKeyedAccount phoneKeyed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(phoneKeyed);
        return await phoneKeyed.IsAsync(cancellationToken) ? PhoneKeysRefusal.Result() : null;
    }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        return await RefusalAsync(http.RequestServices.GetRequiredService<PhoneKeyedAccount>(), http.RequestAborted) is { } refusal
            ? refusal
            : await next(context);
    }
}
