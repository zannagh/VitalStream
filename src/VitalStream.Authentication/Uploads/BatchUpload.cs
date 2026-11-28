// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// One upload batch: samples of one group, sealed by the phone under one data key, which it sealed to that group's key
/// in the stated epochs. <see cref="ContentHash"/> is the phone's <see cref="BatchContentHash"/> of the batch.
/// </summary>
public sealed record BatchUpload(
    Guid BatchId,
    byte[] ContentHash,
    int KeyEpoch,
    string Group,
    int GroupEpoch,
    DataKeyUpload DataKey,
    IReadOnlyList<SampleUpload> Samples)
{
    public override string ToString() => nameof(BatchUpload);
}
