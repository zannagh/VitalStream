// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace VitalStream.Crypto.Encoding;

/// <summary>
/// Builds the VS1 canonical encoding <c>canon(…)</c> used for AEAD associated data and KDF info: each field is a
/// 16-bit big-endian length followed by its bytes. Because every field carries its length, two different field
/// lists never encode to the same bytes.
/// </summary>
/// <remarks>
/// Field encodings: identifiers such as types and groups are printable ASCII without spaces, other strings are strict UTF-8 (no normalization; invalid UTF-16 is rejected), UUIDs are their 16
/// bytes in RFC 9562 network order, integers are signed 64-bit big-endian.
/// </remarks>
public sealed class CanonicalWriter
{
    /// <summary>The largest field length the 16-bit length prefix can express.</summary>
    public const int MaxFieldLength = ushort.MaxValue;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly ArrayBufferWriter<byte> buffer = new();

    public CanonicalWriter Add(ReadOnlySpan<byte> field)
    {
        if (field.Length > MaxFieldLength)
        {
            throw new ArgumentException("A canonical field is longer than 65535 bytes.", nameof(field));
        }

        var destination = buffer.GetSpan(sizeof(ushort) + field.Length);
        BinaryPrimitives.WriteUInt16BigEndian(destination, (ushort)field.Length);
        field.CopyTo(destination[sizeof(ushort)..]);
        buffer.Advance(sizeof(ushort) + field.Length);
        return this;
    }

    public CanonicalWriter Add(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Add(StrictUtf8.GetBytes(value));
    }

    /// <summary>Adds a non-empty identifier of printable ASCII (0x21 to 0x7E), such as a sample type or a group.</summary>
    public CanonicalWriter AddAscii(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length == 0 || value.Any(c => c < '!' || c > '~'))
        {
            throw new ArgumentException("An identifier field must be non-empty printable ASCII without spaces.", nameof(value));
        }

        return Add(value);
    }

    public CanonicalWriter Add(Guid value)
    {
        Span<byte> bytes = stackalloc byte[16];
        value.TryWriteBytes(bytes, bigEndian: true, out _);
        return Add(bytes);
    }

    public CanonicalWriter Add(long value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        return Add(bytes);
    }

    public byte[] ToArray() => buffer.WrittenSpan.ToArray();
}
