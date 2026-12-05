// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Records;

/// <summary>A group key sealed to your public key (HPKE).</summary>
public sealed record SealedGroupKey(Guid WrapId, string Group, int GroupEpoch, byte[] Enc, byte[] Ciphertext);
