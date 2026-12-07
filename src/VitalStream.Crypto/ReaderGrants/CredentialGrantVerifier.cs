// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.ReaderGrants;

/// <summary>
/// Checks a signed credential grant against the account and its identity key, in the order of browser grants: encoding
/// and field rules, account, signature, lifetime, then the verifier's clock.
/// </summary>
public static class CredentialGrantVerifier
{
    /// <summary>The grant, read and checked; the caller still matches its credential, receiver key and groups.</summary>
    /// <exception cref="BrowserGrantException">The first rule the grant breaks.</exception>
    public static CredentialGrant Verify(ReadOnlySpan<byte> signed, Guid userId, ReadOnlySpan<byte> identityPublicKey, long nowMs) =>
        CredentialGrant.From(BrowserGrantVerifier.Check(
            signed, CredentialGrant.Kind, CredentialGrant.MaxLifetimeMs, userId, identityPublicKey, nowMs));
}
