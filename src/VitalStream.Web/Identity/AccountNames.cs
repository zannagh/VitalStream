// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace VitalStream.Web.Identity;

/// <summary>
/// The display name chosen at sign-up: client text, so it is stored and shown but never logged. It is normalized to NFC,
/// and characters that are invisible or change the layout are refused, so that two names that look the same are the
/// same: format characters (zero-width spaces, bidirectional controls), control characters, every space other than
/// U+0020, line and paragraph separators, private-use characters, unpaired surrogates, letters that render as blanks
/// (Hangul fillers, the braille blank) and more than <see cref="MaxMarksPerBase"/> combining marks on one character.
/// </summary>
public static class AccountNames
{
    public const int MaxLength = 64;

    public const int MaxMarksPerBase = 3;

    private static readonly HashSet<int> BlankLetters = [0x115F, 0x1160, 0x3164, 0xFFA0, 0x2800, 0x17B4, 0x17B5];

    public static bool TryNormalize(string? value, [NotNullWhen(true)] out string? name)
    {
        name = null;
        var normalized = value is null || value.Length > MaxLength * 4 ? null : NormalizeOrNull(value)?.Trim();
        if (string.IsNullOrEmpty(normalized) || normalized.Length > MaxLength || !IsAllowed(normalized))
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

    private static bool IsAllowed(string name)
    {
        var marks = 0;
        foreach (var rune in name.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            marks = IsMark(category) ? marks + 1 : 0;
            if (marks > MaxMarksPerBase || !IsAllowed(rune, category))
            {
                return false;
            }
        }

        return true;
    }

    // An unpaired surrogate enumerates as the replacement character, which is refused with it.
    private static bool IsAllowed(Rune rune, UnicodeCategory category)
    {
        if (rune == Rune.ReplacementChar || BlankLetters.Contains(rune.Value))
        {
            return false;
        }

        return category switch
        {
            UnicodeCategory.SpaceSeparator => rune.Value == ' ',
            UnicodeCategory.Format or UnicodeCategory.Control or UnicodeCategory.LineSeparator or
                UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate or
                UnicodeCategory.OtherNotAssigned => false,
            _ => true,
        };
    }

    private static bool IsMark(UnicodeCategory category)
    {
        return category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or
            UnicodeCategory.EnclosingMark;
    }
}
