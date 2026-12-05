// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// The columns an API read loads of a sample. A page is first chosen from these without payloads; <see cref="Nonce"/>
/// and <see cref="Ciphertext"/> are then loaded for its live rows that are not <see cref="TooLarge"/> and whose sizes
/// are those of VS1. Never prints its values.
/// </summary>
internal sealed record ReadRow(
    Guid Uuid,
    string Type,
    TypeGroup Group,
    long StartUs,
    long EndUs,
    Guid SourceId,
    int PayloadVersion,
    Guid DataKeyId,
    int CiphertextBytes,
    bool Deleted,
    long ChangeSeq)
{
    /// <summary>Gets when the record was stored.</summary>
    public DateTimeOffset UploadedAt { get; init; }

    public byte[]? Nonce { get; init; }

    public byte[]? Ciphertext { get; init; }

    /// <summary>Gets a value indicating whether the stored ciphertext is above <see cref="ApiReadLimits.MaxCiphertextBytes"/>; it is then not loaded.</summary>
    public bool TooLarge => !Deleted && CiphertextBytes > ApiReadLimits.MaxCiphertextBytes;

    /// <summary>Gets what returning this row costs against the row budget.</summary>
    public int Units => ApiReadLimits.RowUnits(Deleted || TooLarge ? 0 : CiphertextBytes);

    public override string ToString() => nameof(ReadRow);
}
