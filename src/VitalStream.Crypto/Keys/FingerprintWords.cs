// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Binary;

namespace VitalStream.Crypto.Keys;

/// <summary>
/// A 32-byte key fingerprint as eight words, so the web page and the phone can be compared by eye: word <c>i</c> is
/// number <c>u32_be(bytes 4i..4i+3) mod 7776</c> of the EFF large wordlist. Vector:
/// <c>test/vectors/vs1/fingerprint-words.json</c>.
/// </summary>
public static class FingerprintWords
{
    public const int WordCount = 8;

    private const int FingerprintSize = 32;

    private const int ListSize = 7776;

    private const string ResourceName = "VitalStream.Crypto.eff-large-wordlist.txt";

    private static readonly Lazy<string[]> List = new(Load);

    public static IReadOnlyList<string> For(ReadOnlySpan<byte> fingerprint)
    {
        if (fingerprint.Length != FingerprintSize)
        {
            throw new ArgumentException("A fingerprint is 32 bytes.", nameof(fingerprint));
        }

        var words = new string[WordCount];
        for (var i = 0; i < WordCount; i++)
        {
            var value = BinaryPrimitives.ReadUInt32BigEndian(fingerprint.Slice(i * sizeof(uint), sizeof(uint)));
            words[i] = List.Value[(int)(value % ListSize)];
        }

        return words;
    }

    private static string[] Load()
    {
        using var stream = typeof(FingerprintWords).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The wordlist is missing from the assembly.");
        using var reader = new StreamReader(stream);
        var words = reader.ReadToEnd().Split([' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        return words.Length == ListSize ? words : throw new InvalidOperationException("The wordlist is damaged.");
    }
}
