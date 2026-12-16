// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Crypto;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication;

/// <summary>
/// Tags and checks every column a setup token, invite, or phone setup or recovery code lookup trusts, <c>canon("VS1", "token-row",
/// id_hash, purpose, user_id, expires_at_ms)</c>, under the pepper-derived row key. A valid code of one's own moved to
/// another account, turned into another purpose, or given a later expiry fails it. Whether it was used is not covered:
/// putting back a used row with its earlier tag would pass anyway, and reusing a code needs its secret, which only its
/// issuer holds.
/// </summary>
public sealed class OneTimeTokenIntegrity(InstanceKeys instance)
{
    /// <summary>A new, tagged row; the expiry is kept to whole milliseconds, as the tag covers it.</summary>
    public OneTimeToken Issue(byte[] idHash, TokenPurpose purpose, Guid? userId, DateTimeOffset expiresAt)
    {
        var token = new OneTimeToken
        {
            IdHash = idHash,
            Purpose = purpose,
            UserId = userId,
            ExpiresAt = DateTimeOffset.FromUnixTimeMilliseconds(expiresAt.ToUnixTimeMilliseconds()),
        };
        token.RowMac = Tag(token);
        return token;
    }

    public byte[] Tag(OneTimeToken token) => CredentialRowMac.Compute(instance.Pepper, Fields(token));

    public bool Verify(OneTimeToken token) => token.RowMac is { } mac && CredentialRowMac.Matches(instance.Pepper, Fields(token), mac);

    public override string ToString() => nameof(OneTimeTokenIntegrity);

    private static byte[] Fields(OneTimeToken token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add("token-row")
            .Add(token.IdHash)
            .Add(token.Purpose.ToString())
            .Add(token.UserId?.ToString("N") ?? string.Empty)
            .Add(token.ExpiresAt.ToUnixTimeMilliseconds())
            .ToArray();
    }
}
