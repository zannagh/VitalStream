// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;

namespace VitalStream.Authentication.Passphrases;

/// <summary>
/// Generated passphrases from the EFF large wordlist (7776 words, about 12.9 bits each). The list is embedded in its
/// published order, words only; a test checks it against the SHA-256 of EFF's file.
/// </summary>
public static class Diceware
{
    /// <summary>Six words, about 77 bits: the generated alternative to a passphrase that zxcvbn scores 4.</summary>
    public const int WordCount = 6;

    private const string ResourceName = "VitalStream.Authentication.eff-large-wordlist.txt";

    private static readonly Lazy<string[]> List = new(Load);

    public static IReadOnlyList<string> Words => List.Value;

    /// <summary>A new phrase of <see cref="WordCount"/> words chosen uniformly at random, separated by single spaces.</summary>
    public static string Generate() =>
        string.Join(' ', Enumerable.Range(0, WordCount).Select(_ => List.Value[RandomNumberGenerator.GetInt32(List.Value.Length)]));

    private static string[] Load()
    {
        using var stream = typeof(Diceware).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The wordlist is missing from the assembly.");
        using var reader = new StreamReader(stream);
        var words = reader.ReadToEnd().Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length != 7776 || words.Distinct(StringComparer.Ordinal).Count() != words.Length)
        {
            throw new InvalidOperationException("The wordlist is damaged.");
        }

        return words;
    }
}
