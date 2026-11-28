// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace VitalStream.Authentication.Passphrases;

/// <summary>
/// Offers a generated passphrase without keeping it: the offer token is an HMAC of the account and the phrase under a
/// key that lives only in this process. A phrase counts as generated only with its token, so six words a user picked
/// from the list do not skip the strength check. A restart only invalidates open offers.
/// </summary>
public sealed class PassphraseOffers : IDisposable
{
    private readonly byte[] key = RandomNumberGenerator.GetBytes(32);

    /// <summary>A new generated phrase for <paramref name="userId"/> and its offer token.</summary>
    public (string Passphrase, string Token) Offer(Guid userId)
    {
        var passphrase = Diceware.Generate();
        return (passphrase, Base64Url.EncodeToString(Mac(userId, passphrase)));
    }

    /// <summary>Whether <paramref name="passphrase"/> is exactly a phrase offered to <paramref name="userId"/>.</summary>
    public bool WasOffered(Guid userId, string passphrase, string? token)
    {
        if (token is null || token.Length > 64 || !Base64Url.IsValid(token))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(Base64Url.DecodeFromChars(token), Mac(userId, passphrase));
    }

    public void Dispose() => CryptographicOperations.ZeroMemory(key);

    private byte[] Mac(Guid userId, string passphrase) =>
        HMACSHA256.HashData(key, (byte[])[.. userId.ToByteArray(), .. Encoding.UTF8.GetBytes(passphrase)]);
}
