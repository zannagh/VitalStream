// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.PhoneMoves;

/// <summary>The server's keys sealed to the phone's one-time key (HPKE <c>enc</c> and ciphertext, docs/phone-keys.md).</summary>
public sealed record PhoneMoveHandoffView(byte[] Enc, byte[] Ciphertext);
