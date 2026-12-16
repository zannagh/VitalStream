// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Apple;

/// <summary>What a Sign in with Apple round trip is for. Sealed into its state, so the callback cannot be repurposed.</summary>
public enum AppleIntent
{
    /// <summary>Sign in to the account the Apple user identifier is linked to.</summary>
    SignIn,

    /// <summary>Linking the Apple account to the signed-in account: no longer started, and refused at the callback.</summary>
    Link,
}
