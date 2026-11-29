// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Web.Api;

/// <summary>
/// The credential an API request authenticated as; set once by <see cref="ApiAuthMiddleware"/>. It holds the presented
/// secret for the request, to open the credential's group keys; the middleware zeroes it when the request ends.
/// </summary>
public sealed class ApiCaller
{
    private ApiCredential? credential;

    private byte[]? secret;

    public ApiCredential Credential => credential ?? throw new InvalidOperationException("The request has no credential.");

    public byte[] Secret => secret ?? throw new InvalidOperationException("The request has no credential.");

    public void Set(ApiCredential authenticated, byte[] presentedSecret)
    {
        ArgumentNullException.ThrowIfNull(authenticated);
        ArgumentNullException.ThrowIfNull(presentedSecret);
        if (credential is not null)
        {
            throw new InvalidOperationException("The request already has a credential.");
        }

        (credential, secret) = (authenticated, presentedSecret);
    }

    public override string ToString() => nameof(ApiCaller);
}
