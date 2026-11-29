// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// The columns an API read loads of a sample. <see cref="Ciphertext"/> is null, and not loaded, for a deleted sample
/// and for one above <see cref="ApiReadLimits.MaxCiphertextBytes"/> (then <see cref="TooLarge"/> is set). Never
/// prints its values.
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
    byte[]? Nonce,
    byte[]? Ciphertext,
    bool TooLarge,
    bool Deleted,
    long ChangeSeq)
{
    public override string ToString() => nameof(ReadRow);
}
