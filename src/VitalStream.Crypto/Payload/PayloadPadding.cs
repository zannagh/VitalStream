// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;

namespace VitalStream.Crypto.Payload;

/// <summary>
/// ISO/IEC 7816-4 padding to 64-byte buckets: one 0x80 byte, then zeros up to the next multiple of 64. Every
/// payload gets at least one padding byte, so the padding is always removable.
/// </summary>
internal static class PayloadPadding
{
    public const int BucketSize = 64;

    private const byte Marker = 0x80;

    public static int PaddedLength(int length) => checked(((length / BucketSize) + 1) * BucketSize);

    public static void Pad(ReadOnlySpan<byte> payload, Span<byte> padded)
    {
        payload.CopyTo(padded);
        padded[payload.Length] = Marker;
        padded[(payload.Length + 1)..].Clear();
    }

    /// <summary>Returns the payload length. Called only on authenticated plaintext, so it is no padding oracle.</summary>
    public static int UnpaddedLength(ReadOnlySpan<byte> padded)
    {
        for (var i = padded.Length - 1; i >= 0; i--)
        {
            if (padded[i] == Marker)
            {
                return i;
            }

            if (padded[i] != 0)
            {
                break;
            }
        }

        throw new CryptographicException("The sample payload padding is invalid.");
    }
}
