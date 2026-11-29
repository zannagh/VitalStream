// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>
/// How current a readable group is: the latest end of its samples (microseconds, UTC) and when the sample with that
/// end was uploaded. Both null while the group has no samples.
/// </summary>
public sealed record ApiGroupStatus(string Group, long? LatestEndUs, DateTimeOffset? LatestUploadedAt)
{
    public override string ToString() => nameof(ApiGroupStatus);
}
