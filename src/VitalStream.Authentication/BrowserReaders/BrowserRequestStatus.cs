// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>A request's state, with the grant once the phone answered.</summary>
public sealed record BrowserRequestStatus(BrowserRequestState State, Guid? GrantId, DateTimeOffset? ExpiresAt)
{
    public static BrowserRequestStatus Unknown { get; } = new(BrowserRequestState.Unknown, null, null);

    public override string ToString() => nameof(BrowserRequestStatus);
}
