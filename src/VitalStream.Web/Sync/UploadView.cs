// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>The ack of a batch: the phone saves its anchor only after it. Rejected UUIDs are already stored or tombstoned.</summary>
public sealed record UploadView(int Accepted, IReadOnlyList<Guid> Rejected, int Resealed = 0);
