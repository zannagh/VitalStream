// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using VitalStream.Crypto.Api;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Crypto.Tests;

public sealed class CursorCipherTests
{
    private static readonly byte[] Scope = "synthetic-scope"u8.ToArray();

    [Fact]
    public void Cursor_OpensToItsPosition_AndHidesIt()
    {
        using var pepper = Pepper.Create("synthetic-1");

        var text = CursorCipher.Seal(pepper, Scope, 1234567, -42);

        Assert.True(CursorCipher.TryOpen(pepper, Scope, text, out var first, out var second));
        Assert.Equal((1234567L, -42L), (first, second));
        Assert.NotEqual(text, CursorCipher.Seal(pepper, Scope, 1234567, -42));
        Assert.DoesNotContain("1234567", text, StringComparison.Ordinal);
        Assert.True(text.Length <= CursorCipher.MaxTextLength);
    }

    [Fact]
    public void Cursor_DoesNotOpenUnderAnotherScopeOrPepper()
    {
        using var pepper = Pepper.Create("synthetic-1");
        using var other = Pepper.Create("synthetic-2");
        var text = CursorCipher.Seal(pepper, Scope, 1, 2);

        Assert.False(CursorCipher.TryOpen(pepper, "other-scope"u8, text, out _, out _));
        Assert.False(CursorCipher.TryOpen(other, Scope, text, out _, out _));
    }

    [Fact]
    public void ChangedOrMadeUpText_DoesNotOpen()
    {
        using var pepper = Pepper.Create("synthetic-1");
        var bytes = Base64Url.DecodeFromChars(CursorCipher.Seal(pepper, Scope, 1, 2));

        for (var i = 0; i < bytes.Length; i++)
        {
            var flipped = bytes.ToArray();
            flipped[i] ^= 0x01;
            Assert.False(CursorCipher.TryOpen(pepper, Scope, Base64Url.EncodeToString(flipped), out _, out _));
        }

        Assert.False(CursorCipher.TryOpen(pepper, Scope, null, out _, out _));
        Assert.False(CursorCipher.TryOpen(pepper, Scope, string.Empty, out _, out _));
        Assert.False(CursorCipher.TryOpen(pepper, Scope, "not base64url!", out _, out _));
        Assert.False(CursorCipher.TryOpen(pepper, Scope, Base64Url.EncodeToString(bytes[..^1]), out _, out _));
        Assert.False(CursorCipher.TryOpen(pepper, Scope, new string('A', CursorCipher.MaxTextLength + 1), out _, out _));
    }
}
