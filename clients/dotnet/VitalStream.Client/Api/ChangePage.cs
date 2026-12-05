// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Records;

namespace VitalStream.Client.Api;

/// <summary>A page of the change feed. Keep <paramref name="NextCursor"/> to ask later what changed since.</summary>
public sealed record ChangePage(IReadOnlyList<OpenedRecord> Records, string NextCursor, bool HasMore);
