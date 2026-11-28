// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// Settings under <c>VitalStream:Uploads</c>: how much a device and an account may upload in 24 hours, and how much an
/// account may store at all. Bytes are those of the stored ciphertext. The defaults let a first sync of several years
/// of history finish within a few days and keep one account from filling the disk.
/// </summary>
public sealed class UploadLimits
{
    public const string SectionName = "VitalStream:Uploads";

    public long DeviceDailySamples { get; set; } = 1_000_000;

    public long DeviceDailyBytes { get; set; } = 512L * 1024 * 1024;

    public long AccountDailySamples { get; set; } = 2_000_000;

    public long AccountDailyBytes { get; set; } = 1024L * 1024 * 1024;

    public long AccountMaxSamples { get; set; } = 5_000_000;

    public long AccountMaxBytes { get; set; } = 2048L * 1024 * 1024;
}
