// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.ReaderGrants;

/// <summary>What the phone does: signs a grant with the identity key. The server holds no identity key, so only tests call it.</summary>
internal static class BrowserGrantSigner
{
    /// <exception cref="BrowserGrantException">A field rule is broken.</exception>
    public static byte[] Sign(BrowserGrant grant, Key identityKey)
    {
        ArgumentNullException.ThrowIfNull(grant);
        SigningKeys.RequireEd25519(identityKey);
        var body = grant.ToBody();
        return BrowserGrantCodec.Encode(body, SigningKeys.Algorithm.Sign(identityKey, body));
    }

    /// <exception cref="BrowserGrantException">A field rule is broken.</exception>
    public static byte[] Sign(CredentialGrant grant, Key identityKey)
    {
        ArgumentNullException.ThrowIfNull(grant);
        SigningKeys.RequireEd25519(identityKey);
        var body = grant.ToBody();
        return BrowserGrantCodec.Encode(body, SigningKeys.Algorithm.Sign(identityKey, body));
    }
}
