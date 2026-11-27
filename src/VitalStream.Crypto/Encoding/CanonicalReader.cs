// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace VitalStream.Crypto.Encoding;

/// <summary>
/// Reads a VS1 canonical encoding written by <see cref="CanonicalWriter"/>. Every malformed input (a length running past
/// the end, a field of the wrong size, bytes left over) throws <see cref="CryptographicException"/>.
/// </summary>
internal ref struct CanonicalReader
{
    private const string Malformed = "The encoding is malformed.";

    private ReadOnlySpan<byte> rest;

    public CanonicalReader(ReadOnlySpan<byte> encoded) => rest = encoded;

    public ReadOnlySpan<byte> ReadField()
    {
        if (rest.Length < sizeof(ushort))
        {
            throw new CryptographicException(Malformed);
        }

        var length = BinaryPrimitives.ReadUInt16BigEndian(rest);
        if (rest.Length - sizeof(ushort) < length)
        {
            throw new CryptographicException(Malformed);
        }

        var field = rest.Slice(sizeof(ushort), length);
        rest = rest[(sizeof(ushort) + length)..];
        return field;
    }

    public ReadOnlySpan<byte> ReadField(int expectedLength)
    {
        var field = ReadField();
        return field.Length == expectedLength ? field : throw new CryptographicException(Malformed);
    }

    public long ReadInt64() => BinaryPrimitives.ReadInt64BigEndian(ReadField(sizeof(long)));

    public Guid ReadGuid() => new(ReadField(16), bigEndian: true);

    /// <summary>Reads a non-empty identifier of printable ASCII, the counterpart of <see cref="CanonicalWriter.AddAscii"/>.</summary>
    public string ReadAscii()
    {
        var field = ReadField();
        foreach (var b in field)
        {
            if (b < '!' || b > '~')
            {
                throw new CryptographicException(Malformed);
            }
        }

        return field.IsEmpty ? throw new CryptographicException(Malformed) : System.Text.Encoding.ASCII.GetString(field);
    }

    /// <summary>Reads a field that must hold exactly <paramref name="expected"/> in UTF-8.</summary>
    public void Expect(string expected)
    {
        if (!ReadField().SequenceEqual(System.Text.Encoding.UTF8.GetBytes(expected)))
        {
            throw new CryptographicException(Malformed);
        }
    }

    public readonly bool AtEnd => rest.IsEmpty;

    public readonly void EnsureEnd()
    {
        if (!rest.IsEmpty)
        {
            throw new CryptographicException(Malformed);
        }
    }
}
