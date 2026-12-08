// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Data;

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Sessions;

/// <summary>
/// The <see cref="ICurrentUser"/> of a request: nobody until the session middleware has verified the session cookie.
/// Database contexts take the user when they are created, so a context created earlier stays anonymous.
/// </summary>
public sealed class RequestUser : ICurrentUser
{
    public Guid? UserId { get; private set; }

    /// <summary>Gets the handle of the session the request came with, or null.</summary>
    public Guid? SessionId { get; private set; }

    /// <summary>Gets when the session was created, which is when its passkey sign-in happened.</summary>
    public DateTimeOffset? SignedInAt { get; private set; }

    /// <summary>Gets how the session signed in.</summary>
    public SignInMethod SignedInWith { get; private set; }

    /// <summary>Binds the request to a verified session. Allowed once per request.</summary>
    public void SignIn(Guid userId, Guid sessionId, DateTimeOffset signedInAt, SignInMethod method = SignInMethod.Unknown)
    {
        if (UserId is not null)
        {
            throw new InvalidOperationException("The request is already bound to a session.");
        }

        UserId = userId;
        SessionId = sessionId;
        SignedInAt = signedInAt;
        SignedInWith = method;
    }
}
