// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.PhoneMoves;

/// <summary>The phone's request for the handoff: the move, its code from the QR, and its one-time X25519 public key.</summary>
public sealed record PhoneMoveHandoffRequest(Guid MoveId, byte[]? Code, byte[]? PublicKey);
