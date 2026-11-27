// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics.CodeAnalysis;

namespace VitalStream.Web.Identity;

/// <summary>The display name chosen at sign-up: client text, so it is stored and shown but never logged.</summary>
public static class AccountNames
{
    public const int MaxLength = 64;

    public static bool TryNormalize(string? value, [NotNullWhen(true)] out string? name)
    {
        name = value?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxLength || name.Any(char.IsControl))
        {
            name = null;
            return false;
        }

        return true;
    }
}
