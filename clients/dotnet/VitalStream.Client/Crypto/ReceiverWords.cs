// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace VitalStream.Client.Crypto;

/// <summary>
/// A receiver key's eight words, as the phone shows them before it re-approves the key after the move to phone keys:
/// fingerprint = SHA-256(canon("VS1", "fingerprint", "api-receiver", key)); word i is number u32_be(fingerprint[4i..4i+3])
/// mod 7776 of the EFF large wordlist. Vector: <c>vs1/receiver-words.json</c>.
/// </summary>
internal static class ReceiverWords
{
    private const int ListSize = 7776;

    private static readonly Lazy<string[]> List = new(Load);

    public static IReadOnlyList<string> Of(ReadOnlySpan<byte> publicKey) => Of("api-receiver", publicKey);

    /// <summary>The eight words of <paramref name="publicKey"/> under a fingerprint role: <c>api-receiver</c> or <c>api-signer</c>.</summary>
    public static IReadOnlyList<string> Of(string role, ReadOnlySpan<byte> publicKey)
    {
        if (publicKey.Length != 32)
        {
            throw new ArgumentException("A key has 32 bytes.", nameof(publicKey));
        }

        var fingerprint = SHA256.HashData(Canon.Encode("VS1", "fingerprint", role, publicKey.ToArray()));
        return [.. Enumerable.Range(0, 8).Select(i => List.Value[(int)(BinaryPrimitives.ReadUInt32BigEndian(fingerprint.AsSpan(4 * i)) % ListSize)])];
    }

    private static string[] Load()
    {
        using var stream = typeof(ReceiverWords).Assembly.GetManifestResourceStream("VitalStream.Client.eff-large-wordlist.txt")
            ?? throw new InvalidOperationException("The word list is missing from the assembly.");
        using var reader = new StreamReader(stream);
        var words = reader.ReadToEnd().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length == ListSize ? words : throw new InvalidOperationException("The word list does not have 7776 words.");
    }
}
