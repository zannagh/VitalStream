// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// Settings under <c>VitalStream:Uploads</c>: how much a device and an account may upload in 24 hours, and how much an
/// account may store at all. Bytes are those of the stored ciphertext. Sized for the first sync of a heavy Apple Watch
/// wearer: such a phone writes 10,000 to 20,000 samples a day, so 6 to 8 years of history come to 20 to 50 million
/// samples, at about 700 bytes of ciphertext each (what the first real phone sent). A device may send 5 million samples
/// (4 GiB) a UTC day, so that history arrives within 4 to 10 days; a phone uploading in the background rarely gets that
/// far anyway. An account may hold 60 million samples or 48 GiB, which bounds the disk one account can fill.
/// </summary>
public sealed class UploadLimits
{
    public const string SectionName = "VitalStream:Uploads";

    public long DeviceDailySamples { get; set; } = 5_000_000;

    public long DeviceDailyBytes { get; set; } = 4L * 1024 * 1024 * 1024;

    public long AccountDailySamples { get; set; } = 10_000_000;

    public long AccountDailyBytes { get; set; } = 8L * 1024 * 1024 * 1024;

    public long AccountMaxSamples { get; set; } = 60_000_000;

    public long AccountMaxBytes { get; set; } = 48L * 1024 * 1024 * 1024;
}
