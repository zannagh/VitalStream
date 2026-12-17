// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Context;

/// <summary>Where an account's context data switch stands, as <see cref="ContextSwitch"/> reads it.</summary>
public enum ContextSwitchState
{
    /// <summary>Off: the newest phone manifest the anchor vouches for does not list the location and device groups.</summary>
    Off,

    /// <summary>On: the newest phone manifest the anchor vouches for lists both groups.</summary>
    On,

    /// <summary>
    /// No phone manifest the anchor vouches for says either way (a restored older manifest, say), or the account does not
    /// read as phone-keyed. Not known: context data neither goes out nor is passed over for good until it is settled.
    /// </summary>
    Unvouched,
}
