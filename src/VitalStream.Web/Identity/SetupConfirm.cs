// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>Finishes a key change with the last group of the new recovery code, re-typed.</summary>
public sealed record SetupConfirm(string? LastGroup)
{
    public override string ToString() => nameof(SetupConfirm);
}
