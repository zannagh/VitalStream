// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>When a requested account deletion will be carried out, or null when none is requested.</summary>
public sealed record DeletionView(DateTimeOffset? DueAt);
