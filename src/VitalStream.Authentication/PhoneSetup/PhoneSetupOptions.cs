// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneSetup;

/// <summary>Settings under <c>VitalStream:PhoneSetup</c>: the setup page of a new account (docs/phone-keys.md).</summary>
public sealed class PhoneSetupOptions
{
    public const string SectionName = "VitalStream:PhoneSetup";

    /// <summary>
    /// Gets or sets where the setup page sends the owner to get the app (an App Store or TestFlight link); without one,
    /// the page only names the app. Only https links are shown.
    /// </summary>
    public string? AppLink { get; set; }
}
