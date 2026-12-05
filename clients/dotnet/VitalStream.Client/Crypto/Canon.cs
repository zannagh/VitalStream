// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Binary;
using System.Text;

namespace VitalStream.Client.Crypto;

/// <summary>VS1 canon(…): each field with a 2-byte big-endian length before it.</summary>
internal static class Canon
{
    /// <summary>Text as UTF-8, ids as 16 bytes in network order, numbers as 8 bytes big-endian, bytes as they are.</summary>
    public static byte[] Encode(params object[] fields)
    {
        using var output = new MemoryStream();
        Span<byte> length = stackalloc byte[2];
        foreach (var field in fields)
        {
            var bytes = Bytes(field);
            if (bytes.Length > ushort.MaxValue)
            {
                throw new ArgumentException("A canon field is longer than 65535 bytes.", nameof(fields));
            }

            BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)bytes.Length);
            output.Write(length);
            output.Write(bytes);
        }

        return output.ToArray();
    }

    private static byte[] Bytes(object field)
    {
        switch (field)
        {
            case string text:
                return new UTF8Encoding(false, true).GetBytes(text);
            case Guid id:
                return id.ToByteArray(bigEndian: true);
            case long number:
                return BigEndian(number);
            case int number:
                return BigEndian(number);
            case byte[] bytes:
                return bytes;
            default:
                throw new ArgumentException("A canon field is text, an id, a number or bytes.", nameof(field));
        }
    }

    private static byte[] BigEndian(long value)
    {
        var bytes = new byte[sizeof(long)];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        return bytes;
    }
}
