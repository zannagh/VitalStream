// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>Unlocks the session, or re-enters the passphrase for a sensitive action. Never prints its value.</summary>
public sealed record UnlockRequest(string? Passphrase)
{
    public override string ToString() => nameof(UnlockRequest);
}
