// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// Crockford base32 for lengths that are a multiple of 5 bytes: most significant bit first, no padding. Decoding
/// ignores hyphens and spaces, accepts lower case and reads I and L as 1, O as 0. Only ASCII is accepted, so no
/// other script's letter can case-map onto a digit.
/// </summary>
internal static class CrockfordBase32
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string Encode(ReadOnlySpan<byte> data)
    {
        var chars = new char[data.Length * 8 / 5];
        var bitCount = 0;
        var accumulator = 0;
        var position = 0;
        foreach (var value in data)
        {
            accumulator = (accumulator << 8) | value;
            bitCount += 8;
            while (bitCount >= 5)
            {
                bitCount -= 5;
                chars[position++] = Alphabet[(accumulator >> bitCount) & 31];
            }
        }

        return new string(chars);
    }

    /// <summary>Decodes into <paramref name="output"/>; false if a character is invalid or the length differs.</summary>
    public static bool TryDecode(string text, Span<byte> output)
    {
        var bitCount = 0;
        var accumulator = 0;
        var position = 0;
        foreach (var c in text)
        {
            if (c is '-' or ' ')
            {
                continue;
            }

            var digit = char.IsAscii(c) ? Digit(char.ToUpperInvariant(c)) : -1;
            if (digit < 0 || position == output.Length)
            {
                return false;
            }

            accumulator = ((accumulator << 5) | digit) & 0xFFF;
            bitCount += 5;
            if (bitCount >= 8)
            {
                bitCount -= 8;
                output[position++] = (byte)(accumulator >> bitCount);
            }
        }

        return position == output.Length && bitCount == 0;
    }

    private static int Digit(char c) => c switch
    {
        'I' or 'L' => 1,
        'O' => 0,
        _ => Alphabet.IndexOf(c, StringComparison.Ordinal),
    };
}
