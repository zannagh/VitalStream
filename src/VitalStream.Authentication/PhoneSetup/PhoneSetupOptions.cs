// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneSetup;

/// <summary>Settings under <c>VitalStream:PhoneSetup</c>: phone keys from account creation on (docs/phone-keys.md).</summary>
public sealed class PhoneSetupOptions
{
    public const string SectionName = "VitalStream:PhoneSetup";

    /// <summary>
    /// Gets or sets a value indicating whether new accounts are made for phone keys: they start awaiting a phone, the
    /// anchor records their opt-in, and the setup QR and <c>/sync/v1/setup/enrol</c> answer. Off by default, until the
    /// rest of the setup (the phone's first manifest, the new setup page) is in place; while off, accounts are made as
    /// before and both endpoints answer 404.
    /// </summary>
    public bool Enabled { get; set; }
}
