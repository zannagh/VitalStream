// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneSetup;

/// <summary>Sizes and lifetimes of setup codes.</summary>
public static class PhoneSetupPolicy
{
    /// <summary>128 bits.</summary>
    public const int CodeBytes = 16;

    /// <summary>How long a setup code may be used; a new one replaces any older unused one.</summary>
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(15);

    /// <summary>How long an enrolled phone may take to finish setup before a new setup QR unpairs it.</summary>
    public static readonly TimeSpan StalePhoneAfter = TimeSpan.FromHours(1);
}
