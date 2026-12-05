// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Management;

/// <summary>A group key sealed to a public key: to the agent from the server, or to a receiver from the agent.</summary>
public sealed record AgentWrap(Guid WrapId, string Group, int GroupEpoch, byte[] Enc, byte[] Ciphertext);
