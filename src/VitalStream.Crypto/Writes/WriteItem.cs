// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.Writes;

/// <summary>
/// The fields of a write-queue item that the queue-signing key signs and the phone checks before it opens the payload.
/// </summary>
/// <param name="WriteId">The item's id; also the item id of the payload's HPKE context.</param>
/// <param name="UserId">The account.</param>
/// <param name="DeviceId">The one device that may apply it.</param>
/// <param name="CredentialId">The API credential that asked for it.</param>
/// <param name="Operation"><see cref="WriteItemSigner.Create"/> or <see cref="WriteItemSigner.Delete"/>.</param>
/// <param name="Type">The HealthKit type identifier.</param>
/// <param name="Tier"><see cref="WriteItemSigner.Standard"/> or <see cref="WriteItemSigner.Restricted"/>.</param>
/// <param name="Confirmation"><see cref="WriteItemSigner.Auto"/>, <see cref="WriteItemSigner.FirstUse"/> or <see cref="WriteItemSigner.Every"/>.</param>
/// <param name="PayloadHash">SHA-256 of the sealed payload (encapsulated key, then ciphertext).</param>
/// <param name="ExpiresAtMs">When the phone must stop applying it, milliseconds since the Unix epoch, UTC.</param>
public sealed record WriteItem(
    Guid WriteId,
    Guid UserId,
    Guid DeviceId,
    Guid CredentialId,
    string Operation,
    string Type,
    string Tier,
    string Confirmation,
    byte[] PayloadHash,
    long ExpiresAtMs)
{
    public override string ToString() => nameof(WriteItem);
}
