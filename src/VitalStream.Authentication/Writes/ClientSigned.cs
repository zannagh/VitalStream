// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Writes;

/// <summary>What a write client sent with a write on a phone-keyed account: the message it signed, when, and the signature.</summary>
public sealed record ClientSigned(byte[] Message, long SignedAtMs, byte[] Signature)
{
    public override string ToString() => nameof(ClientSigned);
}
