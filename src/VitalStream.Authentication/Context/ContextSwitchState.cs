// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Context;

/// <summary>Where an account's context data switch stands, as <see cref="ContextSwitch"/> reads it.</summary>
public enum ContextSwitchState
{
    /// <summary>Off: the flag is off, or the anchored manifest does not list the location and device groups.</summary>
    Off,

    /// <summary>On: the flag is on and the anchored manifest lists both groups.</summary>
    On,

    /// <summary>
    /// The flag is on but no manifest this server vouches for says so (a restored older manifest, say). Not known: context
    /// data neither goes out nor is passed over for good until it is settled.
    /// </summary>
    Unvouched,
}
