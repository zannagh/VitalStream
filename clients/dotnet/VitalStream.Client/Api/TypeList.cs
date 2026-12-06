// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Api;

/// <summary>The body of <c>GET /api/v1/types</c>.</summary>
internal sealed record TypeList(IReadOnlyList<TypeSpan> Types);
