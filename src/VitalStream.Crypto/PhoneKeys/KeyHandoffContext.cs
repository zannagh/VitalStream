// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>What the server's key handoff at the move to phone keys is bound to; opening it for anything else fails.</summary>
/// <param name="UserId">The account moving.</param>
/// <param name="MoveId">The move the owner started on the web.</param>
/// <param name="OldCounter">The counter of the last server manifest.</param>
/// <param name="OldManifestHash">The SHA-256 of the last server manifest, as signed.</param>
public sealed record KeyHandoffContext(Guid UserId, Guid MoveId, long OldCounter, byte[] OldManifestHash)
{
    public override string ToString() => nameof(KeyHandoffContext);

    /// <summary><c>canon("VS1", "key-handoff", 2, user_id, move_id, old_counter, old_manifest_hash)</c>.</summary>
    internal byte[] ToHpkeInfo() => new CanonicalWriter()
        .Add(Vs1Suite.Name)
        .Add(Vs1Suite.KeyHandoffLabel)
        .Add(PhoneManifest.Version)
        .Add(UserId)
        .Add(MoveId)
        .Add(OldCounter)
        .Add(OldManifestHash)
        .ToArray();
}
