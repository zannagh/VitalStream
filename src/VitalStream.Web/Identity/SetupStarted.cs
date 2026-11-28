// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>The recovery code, shown this once. Never printed.</summary>
public sealed record SetupStarted(string RecoveryCode)
{
    public override string ToString() => nameof(SetupStarted);
}
