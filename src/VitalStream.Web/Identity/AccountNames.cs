// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace VitalStream.Web.Identity;

/// <summary>
/// The display name chosen at sign-up: client text, so it is stored and shown but never logged. It is normalized to NFC,
/// and invisible or layout-changing characters (format characters such as zero-width spaces and bidirectional controls,
/// control characters, line and paragraph separators, private-use characters and unpaired surrogates) are refused, so that two names
/// that look the same are the same.
/// </summary>
public static class AccountNames
{
    public const int MaxLength = 64;

    public static bool TryNormalize(string? value, [NotNullWhen(true)] out string? name)
    {
        name = null;
        var normalized = value is null || value.Length > MaxLength * 4 ? null : NormalizeOrNull(value)?.Trim();
        if (string.IsNullOrEmpty(normalized) || normalized.Length > MaxLength || !normalized.EnumerateRunes().All(IsAllowed))
        {
            return false;
        }

        name = normalized;
        return true;
    }

    // Normalization may throw on malformed text; such a string is refused.
    private static string? NormalizeOrNull(string value)
    {
        try
        {
            return value.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // An unpaired surrogate enumerates as the replacement character, which is refused with it.
    private static bool IsAllowed(Rune rune)
    {
        return rune != Rune.ReplacementChar && Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Format or UnicodeCategory.Control or
            UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or
            UnicodeCategory.Surrogate or UnicodeCategory.OtherNotAssigned);
    }
}
