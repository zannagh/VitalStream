// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Export;

/// <summary>A live sample: its plaintext columns as stored, and its payload as the phone sealed it.</summary>
public sealed record ExportSample(
    Guid Uuid,
    string Type,
    string Group,
    long StartUs,
    long EndUs,
    Guid SourceId,
    int PayloadVersion,
    Guid DataKeyId,
    byte[]? Nonce,
    byte[]? Ciphertext,
    DateTimeOffset UploadedAt);
