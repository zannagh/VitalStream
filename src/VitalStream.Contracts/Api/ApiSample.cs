// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>
/// One sample. Times are microseconds since the Unix epoch, UTC. <c>payload</c> is the decrypted payload text
/// (versioned JSON written by the phone), set only when <c>payloadStatus</c> is <c>Ok</c>.
/// </summary>
public sealed record ApiSample(
    Guid Uuid,
    string Type,
    string Group,
    long StartUs,
    long EndUs,
    Guid SourceId,
    int PayloadVersion,
    PayloadStatus PayloadStatus,
    string? Payload)
{
    /// <summary>Prints no values: they are health data.</summary>
    public override string ToString() => nameof(ApiSample);
}
