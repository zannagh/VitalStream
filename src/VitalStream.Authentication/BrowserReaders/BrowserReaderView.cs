// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>A browser reader as the devices page and the phone list it: never its key or wraps.</summary>
public sealed record BrowserReaderView(
    Guid Id,
    IReadOnlyList<string> Groups,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset? StoppedAt,
    bool CacheOn)
{
    public override string ToString() => nameof(BrowserReaderView);
}
