// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Api;

/// <summary>Per readable group: the latest sample end and when it was uploaded; null when there is none.</summary>
public sealed record GroupStatus(string Group, long? LatestEndUs, DateTimeOffset? LatestUploadedAt);
