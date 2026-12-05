// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;

namespace VitalStream.Client.Records;

/// <summary>A record with its payload opened.</summary>
/// <param name="Record">The record as it arrived.</param>
/// <param name="Status">Whether the payload opened.</param>
/// <param name="Payload">The payload's JSON as UTF-8 bytes; only for <see cref="RecordStatus.Opened"/>.</param>
public sealed record OpenedRecord(SealedRecord Record, RecordStatus Status, byte[]? Payload)
{
    /// <summary>Parses the payload; null when there is none.</summary>
    public JsonDocument? ParsePayload() => Payload is null ? null : JsonDocument.Parse(Payload);
}
