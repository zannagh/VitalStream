// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Passkeys;

/// <summary>A verified passkey sign-in: whose account, and which of its passkeys.</summary>
public sealed record PasskeySignIn(Guid UserId, Guid PasskeyId)
{
    public override string ToString() => nameof(PasskeySignIn);
}
