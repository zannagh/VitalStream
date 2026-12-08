// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Passkeys;

/// <summary>What a sealed ceremony may finish; one kind is never accepted for the other.</summary>
public enum CeremonyKind
{
    Registration,
    Login,

    /// <summary>A further passkey for an existing account; never a new account.</summary>
    AddPasskey,
}
