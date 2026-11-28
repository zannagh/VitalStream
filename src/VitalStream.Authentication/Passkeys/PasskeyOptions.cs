// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Passkeys;

/// <summary>The relying party, taken from the instance's public origin by the web host.</summary>
public sealed class PasskeyOptions
{
    /// <summary>Gets or sets the normalized public origin; null when none is configured, and then no ceremony verifies.</summary>
    public string? Origin { get; set; }
}
