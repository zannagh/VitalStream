// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>When a scheduled reset will be carried out, or null when none is scheduled.</summary>
public sealed record ResetView(DateTimeOffset? DueAt);
