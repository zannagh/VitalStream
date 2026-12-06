// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Records;

namespace VitalStream.Client.Api;

/// <summary>A page of the change feed as it arrives, before opening.</summary>
internal sealed record ChangePageBody(SealedKeys Keys, IReadOnlyList<SealedRecord> Records, string NextCursor, bool HasMore);
