// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Crypto.Writes;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Writes;

/// <summary>
/// A write client's signing key on a phone-keyed account: it signs each write it sends, at the host's current time, as the
/// client libraries do. The caller disposes it.
/// </summary>
internal sealed class WriteSigner(IdentityHost host, Guid userId, Guid credentialId, Key key) : IDisposable
{
    /// <summary><paramref name="body"/> with its signing time and the client's signature over exactly this write.</summary>
    public object Signed(WriteBody body)
    {
        var at = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var write = new ClientWrite(userId, credentialId, body.IdempotencyKey, body.Type, body.StartUs, body.EndUs, body.Value, body.Unit, null, at);
        var signature = ClientWriteSignature.Sign(key, ClientWriteSignature.CreateMessage(write));
        return new { body.IdempotencyKey, body.Type, body.StartUs, body.EndUs, body.Value, body.Unit, signedAtMs = at, signature };
    }

    /// <summary>The signing time and the client's signature over the deletion of <paramref name="sample"/> under <paramref name="idempotencyKey"/>.</summary>
    public (long At, byte[] Signature) SignedDelete(Guid sample, string idempotencyKey)
    {
        var at = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        return (at, ClientWriteSignature.Sign(key, ClientWriteSignature.DeleteMessage(userId, credentialId, idempotencyKey, sample, at)));
    }

    public void Dispose() => key.Dispose();
}
