// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Push;

/// <summary>What APNs made of a hint.</summary>
public enum PushResult
{
    Sent,

    /// <summary>The device token is no longer valid (unregistered or malformed); it should be forgotten.</summary>
    TokenGone,

    /// <summary>Any other failure; the hint is dropped (the phone still polls).</summary>
    Failed,
}
