// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Export;

/// <summary>A data key as the phone sealed it to a group key (HPKE), with its commitment tag.</summary>
public sealed record ExportDataKey(Guid Id, string Group, int GroupEpoch, byte[] HpkeEnc, byte[] WrappedDek, byte[] CommitTag);
