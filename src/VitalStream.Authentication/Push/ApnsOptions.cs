// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Push;

/// <summary>
/// Settings under <c>VitalStream:Apns</c>. The APNs key and its ids are not here: they come from the environment, see
/// <see cref="ApnsSecrets"/>. Off by default: then no hint is ever sent and the push-token endpoints do not exist, and
/// phones rely on polling.
/// </summary>
public sealed class ApnsOptions
{
    public const string SectionName = "VitalStream:Apns";

    /// <summary>Gets or sets a value indicating whether silent hints are sent to phones through APNs.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether hints go to Apple's development (sandbox) gateway.</summary>
    public bool UseSandbox { get; set; }
}
