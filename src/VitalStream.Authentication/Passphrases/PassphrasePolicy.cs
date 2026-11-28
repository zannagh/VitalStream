// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace VitalStream.Authentication.Passphrases;

/// <summary>
/// The strength floor of a new passphrase: zxcvbn score 4 (the top score), with the account name as a known word, or
/// exactly the phrase the server generated and offered (<see cref="PassphraseOffers"/>). The result of zxcvbn holds
/// the passphrase, so it never leaves this class.
/// </summary>
public static class PassphrasePolicy
{
    /// <summary>Longer input is refused before zxcvbn, whose cost grows faster than the length.</summary>
    public const int MaxLength = 256;

    private const int RequiredScore = 4;

    /// <summary>Whether the passphrase is well-formed text of an allowed length; the KDF refuses anything else.</summary>
    public static bool IsWellFormed([NotNullWhen(true)] string? passphrase) =>
        !string.IsNullOrEmpty(passphrase)
        && passphrase.Length <= MaxLength
        && passphrase.EnumerateRunes().All(rune => rune != Rune.ReplacementChar && !Rune.IsControl(rune));

    public static bool IsStrongEnough(string passphrase, string accountName)
    {
        if (!IsWellFormed(passphrase))
        {
            return false;
        }

        string[] known = [accountName, .. accountName.Split(' ', StringSplitOptions.RemoveEmptyEntries)];
        return Zxcvbn.Core.EvaluatePassword(passphrase, known).Score >= RequiredScore;
    }
}
