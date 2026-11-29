// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Browsing;

/// <summary>
/// The columns of a stored sample that reading it needs. <see cref="Ciphertext"/> is left in the database, and
/// <see cref="TooLarge"/> set, when it is longer than <see cref="SampleBrowser.MaxCiphertextBytes"/>. Never prints its
/// values.
/// </summary>
public sealed record SampleRow(
    Guid Uuid,
    string Type,
    long StartUs,
    long EndUs,
    Guid SourceId,
    int PayloadVersion,
    Guid DataKeyId,
    byte[]? Nonce,
    byte[]? Ciphertext,
    bool TooLarge)
{
    public override string ToString() => nameof(SampleRow);
}
