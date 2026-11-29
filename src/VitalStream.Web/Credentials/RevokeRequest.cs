// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Credentials;

/// <summary>Why a credential is revoked: <c>routine</c>, or <c>leaked</c> (rotates the groups it could read).</summary>
public sealed record RevokeRequest(string? Reason)
{
    public const string Routine = "routine";

    public const string Leaked = "leaked";
}
