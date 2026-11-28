// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>Asks for a reset; <see cref="Confirm"/> must be the word <c>erase</c>.</summary>
public sealed record ResetRequest(string? Confirm);
