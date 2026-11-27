// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// The 160-bit recovery code, shown once at setup as 8 groups of 4 Crockford base32 characters
/// (<c>XXXX-XXXX-…</c>). It unwraps the root key without the pepper, so losing the pepper is recoverable.
/// </summary>
public sealed class RecoveryCode : IDisposable
{
    public const int Size = 20;

    private const int GroupLength = 4;

    private readonly byte[] bytes;

    private bool disposed;

    private RecoveryCode(byte[] bytes) => this.bytes = bytes;

    internal ReadOnlySpan<byte> Bytes
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return bytes;
        }
    }

    public static RecoveryCode Create() => new(RandomNumberGenerator.GetBytes(Size));

    /// <summary>Parses a typed code: case, hyphens and spaces do not matter, and I, L and O read as 1, 1 and 0.</summary>
    /// <exception cref="FormatException">The text is not a recovery code. The message never repeats the input.</exception>
    public static RecoveryCode Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var value = new byte[Size];
        if (!CrockfordBase32.TryDecode(text, value))
        {
            CryptographicOperations.ZeroMemory(value);
            throw new FormatException("The text is not a recovery code.");
        }

        return new RecoveryCode(value);
    }

    /// <summary>Formats the code for the one-time display at setup. Never log the result.</summary>
    public string Format()
    {
        var text = CrockfordBase32.Encode(Bytes);
        return string.Join('-', Enumerable.Range(0, text.Length / GroupLength).Select(i => text.Substring(i * GroupLength, GroupLength)));
    }

    public void Dispose()
    {
        disposed = true;
        CryptographicOperations.ZeroMemory(bytes);
    }

    public override string ToString() => nameof(RecoveryCode);

    /// <summary>Copies the code bytes; the caller zeroes its own copy.</summary>
    internal static RecoveryCode FromBytes(ReadOnlySpan<byte> value) =>
        value.Length == Size ? new RecoveryCode(value.ToArray()) : throw new ArgumentException("A recovery code is 20 bytes.", nameof(value));
}
