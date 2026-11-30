// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>The phone's APNs device token, as hex.</summary>
public sealed record PushTokenRequest(string? Token)
{
    public override string ToString() => nameof(PushTokenRequest);
}
