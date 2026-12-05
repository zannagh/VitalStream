// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json.Serialization;

namespace VitalStream.Client.Records;

/// <summary>One stored or deleted record, as the API and webhooks send it. A deleted one carries only its identity.</summary>
/// <param name="Change"><c>stored</c> or <c>deleted</c>.</param>
/// <param name="Seq">Keep the record with the highest value per <paramref name="Uuid"/>.</param>
/// <param name="Uuid">The sample's id.</param>
/// <param name="Type">The HealthKit or VitalStream type identifier.</param>
/// <param name="Group">The key group.</param>
/// <param name="StartUs">Start, microseconds since 1970, UTC.</param>
/// <param name="EndUs">End, microseconds since 1970, UTC.</param>
/// <param name="SourceId">The device or source the sample came from.</param>
/// <param name="PayloadVersion">The payload's format version.</param>
/// <param name="DataKeyId">The data key that sealed the payload.</param>
/// <param name="Nonce">The ChaCha20-Poly1305 nonce.</param>
/// <param name="Ciphertext">The sealed payload; missing when it was too large or its keys are damaged.</param>
public sealed record SealedRecord(
    string Change,
    long Seq,
    Guid Uuid,
    string Type,
    string Group,
    long? StartUs = null,
    long? EndUs = null,
    Guid? SourceId = null,
    int? PayloadVersion = null,
    Guid? DataKeyId = null,
    byte[]? Nonce = null,
    byte[]? Ciphertext = null)
{
    /// <summary>The value of <see cref="Change"/> for a deletion.</summary>
    public const string Deleted = "deleted";

    /// <summary>Stands in for a record that arrived as null; it is always refused.</summary>
    public static readonly SealedRecord Malformed = new(string.Empty, 0, Guid.Empty, string.Empty, string.Empty);

    /// <summary>Gets a value indicating whether the record says the sample was deleted.</summary>
    [JsonIgnore]
    public bool IsDeleted => string.Equals(Change, Deleted, StringComparison.Ordinal);
}
