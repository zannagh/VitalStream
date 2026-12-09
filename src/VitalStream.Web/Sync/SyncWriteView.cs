// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>
/// A queued write as the phone fetches it. The phone recomputes the payload hash from <c>hpkeEnc</c> and
/// <c>ciphertext</c>, checks <c>signature</c> against its pinned queue-signing key over every other field, and opens the
/// payload with its device key. Byte fields are base64.
/// </summary>
public sealed record SyncWriteView(
    Guid Id,
    Guid CredentialId,
    string Operation,
    string Type,
    string Tier,
    string Confirmation,
    long ExpiresAtMs,
    byte[] HpkeEnc,
    byte[] Ciphertext,
    byte[] Signature,
    byte[]? ClientSignature = null,
    long? ClientSignedAtMs = null,
    byte[]? ClientGrant = null)
{
    public override string ToString() => nameof(SyncWriteView);
}
