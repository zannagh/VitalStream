// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Records;

namespace VitalStream.Client.Api;

/// <summary>A page of opened samples. Send <paramref name="NextCursor"/> back with the same query for the next one.</summary>
public sealed record RecordPage(IReadOnlyList<OpenedRecord> Records, string? NextCursor);
