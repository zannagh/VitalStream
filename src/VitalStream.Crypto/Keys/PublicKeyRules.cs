// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Numerics;

namespace VitalStream.Crypto.Keys;

/// <summary>
/// Public-key checks that some Ed25519 and X25519 implementations skip (CryptoKit among them), written as explicit
/// rules so every client applies the same ones. A key is refused if its encoding is not canonical (the field element is
/// at least 2^255 - 19, or, for X25519, the unused top bit is set) or if it is one of the points of small order, the
/// same lists libsodium uses. Keys from a real key generator never trip these rules.
/// </summary>
internal static class PublicKeyRules
{
    private static readonly BigInteger FieldPrime = BigInteger.Pow(2, 255) - 19;

    /// <summary>The y-coordinates (sign bit cleared) of the Edwards points of order 1, 2, 4 and 8.</summary>
    private static readonly byte[][] SmallOrderEd25519 =
    [
        Convert.FromHexString("0000000000000000000000000000000000000000000000000000000000000000"),
        Convert.FromHexString("0100000000000000000000000000000000000000000000000000000000000000"),
        Convert.FromHexString("ecffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff7f"),
        Convert.FromHexString("26e8958fc2b227b045c3f489f2ef98f0d5dfac05d3c63339b13802886d53fc05"),
        Convert.FromHexString("c7176a703d4dd84fba3c0b760d10670f2a2053fa2c39ccc64ec7fd7792ac037a"),
    ];

    /// <summary>The u-coordinates of the Montgomery points of order 1, 2, 4 and 8.</summary>
    private static readonly byte[][] SmallOrderX25519 =
    [
        Convert.FromHexString("0000000000000000000000000000000000000000000000000000000000000000"),
        Convert.FromHexString("0100000000000000000000000000000000000000000000000000000000000000"),
        Convert.FromHexString("ecffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff7f"),
        Convert.FromHexString("e0eb7a7c3b41b8ae1656e3faf19fc46ada098deb9c32b1fd866205165f49b800"),
        Convert.FromHexString("5f9c95bca3508c24b1d0b1559c83ef5b04445cc4581c8e86d8224eddd09f1157"),
    ];

    public static bool IsAcceptableEd25519(ReadOnlySpan<byte> publicKey)
    {
        if (publicKey.Length != 32)
        {
            return false;
        }

        Span<byte> y = stackalloc byte[32];
        publicKey.CopyTo(y);
        y[31] &= 0x7f;
        return IsCanonical(y) && !IsListed(y, SmallOrderEd25519);
    }

    public static bool IsAcceptableX25519(ReadOnlySpan<byte> publicKey) =>
        publicKey.Length == 32 && (publicKey[31] & 0x80) == 0 && IsCanonical(publicKey) && !IsListed(publicKey, SmallOrderX25519);

    private static bool IsCanonical(ReadOnlySpan<byte> littleEndian) =>
        new BigInteger(littleEndian, isUnsigned: true, isBigEndian: false) < FieldPrime;

    private static bool IsListed(ReadOnlySpan<byte> value, byte[][] list)
    {
        foreach (var entry in list)
        {
            if (value.SequenceEqual(entry))
            {
                return true;
            }
        }

        return false;
    }
}
