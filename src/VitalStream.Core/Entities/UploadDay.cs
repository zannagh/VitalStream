// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// What one device uploaded on one UTC day: samples and ciphertext bytes. Kept by the database trigger on samples,
/// never written by the application; the daily upload budgets read it instead of counting samples.
/// </summary>
public sealed class UploadDay
{
    public Guid UserId { get; set; }

    public Guid DeviceId { get; set; }

    public DateOnly Day { get; set; }

    public long Samples { get; set; }

    public long Bytes { get; set; }
}
