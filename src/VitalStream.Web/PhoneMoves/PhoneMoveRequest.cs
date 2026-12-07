// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.PhoneMoves;

/// <summary>The owner's start of a move: the typed words (<see cref="PhoneMoveEndpoints.ConfirmWords"/>).</summary>
public sealed record PhoneMoveRequest(string? Confirm);
