// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json.Serialization;

namespace VitalStream.Contracts.Api;

/// <summary>
/// One record as stored: sealed. <c>change</c> is <c>stored</c> or <c>deleted</c>. A deleted one carries nothing more than
/// its identity. A stored one without <c>ciphertext</c> is too large, or its stored keys are damaged.
/// </summary>
public sealed record SealedRecord(string Change, long Seq, Guid Uuid, string Type, string Group)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? StartUs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? EndUs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? SourceId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PayloadVersion { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? DataKeyId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Nonce { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Ciphertext { get; init; }

    /// <summary>Prints no values: they are health metadata.</summary>
    public override string ToString() => nameof(SealedRecord);
}
