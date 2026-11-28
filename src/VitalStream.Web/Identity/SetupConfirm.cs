// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>Finishes account setup with the last group of the recovery code, re-typed.</summary>
public sealed record SetupConfirm(string? LastGroup)
{
    public override string ToString() => nameof(SetupConfirm);
}
