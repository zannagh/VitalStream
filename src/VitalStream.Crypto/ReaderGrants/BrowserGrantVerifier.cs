// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.ReaderGrants;

/// <summary>
/// Checks a signed browser grant against the account and its identity key, in the order every implementation uses
/// (docs/web-reading.md): encoding and field rules, account, signature, lifetime, then the verifier's clock.
/// </summary>
public static class BrowserGrantVerifier
{
    /// <summary>The grant, read and checked; the caller still matches its id, receiver key and groups to what it expects.</summary>
    /// <exception cref="BrowserGrantException">The first rule the grant breaks.</exception>
    public static BrowserGrant Verify(ReadOnlySpan<byte> signed, Guid userId, ReadOnlySpan<byte> identityPublicKey, long nowMs) =>
        BrowserGrant.From(Check(signed, BrowserGrant.Kind, BrowserGrant.MaxLifetimeMs, userId, identityPublicKey, nowMs));

    /// <summary>The fields of a grant of <paramref name="kind"/>, read and checked in the shared order.</summary>
    /// <exception cref="BrowserGrantException">The first rule the grant breaks.</exception>
    internal static GrantFields Check(
        ReadOnlySpan<byte> signed, string kind, long maxLifetimeMs, Guid userId, ReadOnlySpan<byte> identityPublicKey, long nowMs)
    {
        var (grant, body, signature) = BrowserGrantCodec.Parse(signed, kind);
        Require(grant.UserId == userId, BrowserGrantRefusal.OtherAccount);
        Require(SigningKeys.Verify(identityPublicKey, body, signature), BrowserGrantRefusal.BadSignature);
        Require(
            grant.ExpiresAtMs > grant.IssuedAtMs && grant.ExpiresAtMs - grant.IssuedAtMs <= maxLifetimeMs,
            BrowserGrantRefusal.BadLifetime);
        Require(grant.IssuedAtMs - BrowserGrant.MaxAheadMs <= nowMs, BrowserGrantRefusal.ClockAhead);
        Require(nowMs < grant.ExpiresAtMs, BrowserGrantRefusal.Expired);
        return grant;
    }

    private static void Require(bool condition, BrowserGrantRefusal refusal)
    {
        if (!condition)
        {
            throw new BrowserGrantException(refusal);
        }
    }
}
