// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.PhoneMoves;

/// <summary>
/// A move under way: its id, and, once at its start, the one-time code for the QR (16 bytes; never shown again), until
/// <paramref name="CodeExpiresAt"/>. <paramref name="State"/> is <c>started</c> or <c>handedOff</c>.
/// </summary>
public sealed record PhoneMoveView(Guid MoveId, byte[]? Code, DateTimeOffset CodeExpiresAt, DateTimeOffset Until, string State);
