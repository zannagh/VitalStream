// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Records;

namespace VitalStream.Client.Api;

/// <summary>A page of samples as it arrives, before opening; one sample has no cursor.</summary>
internal sealed record SamplePageBody(SealedKeys Keys, IReadOnlyList<SealedRecord> Records, string? NextCursor = null);
