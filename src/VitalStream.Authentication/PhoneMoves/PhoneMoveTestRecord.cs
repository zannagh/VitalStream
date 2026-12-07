// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// One stored record, sealed as stored, with its data key sealed to its group key at <paramref name="GroupEpoch"/>: what
/// the phone opens with the handed-over keys before it moves (the test read, docs/phone-keys.md).
/// </summary>
public sealed record PhoneMoveTestRecord(
    Guid Uuid,
    string Type,
    string Group,
    int GroupEpoch,
    long StartUs,
    long EndUs,
    Guid SourceId,
    int PayloadVersion,
    byte[] Nonce,
    byte[] Ciphertext,
    byte[] Enc,
    byte[] Wrapped,
    byte[] CommitTag)
{
    public override string ToString() => nameof(PhoneMoveTestRecord);
}
