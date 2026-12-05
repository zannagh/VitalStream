// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Crypto;

/// <summary>VS1 payload padding: 0x80, then zeros, to a multiple of 64 bytes.</summary>
internal static class Padding
{
    public const int Bucket = 64;

    /// <summary>The payload without its padding, or null when the padding is not exactly as VS1 writes it.</summary>
    public static byte[]? Remove(byte[] padded)
    {
        if (padded.Length == 0 || padded.Length % Bucket != 0)
        {
            return null;
        }

        var marker = Array.LastIndexOf(padded, (byte)0x80);
        if (marker < padded.Length - Bucket)
        {
            return null;
        }

        for (var i = marker + 1; i < padded.Length; i++)
        {
            if (padded[i] != 0)
            {
                return null;
            }
        }

        return padded[..marker];
    }
}
