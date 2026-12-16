// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Tests.Writes;

/// <summary>The body of <c>POST /api/v1/writes</c>, before a write client of a phone-keyed account signs it.</summary>
internal sealed record WriteBody(string IdempotencyKey, string Type, long StartUs, long EndUs, double Value, string? Unit);
