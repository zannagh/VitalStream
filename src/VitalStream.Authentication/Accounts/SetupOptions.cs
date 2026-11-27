// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Accounts;

/// <summary>Settings under <c>VitalStream:Setup</c>.</summary>
public sealed class SetupOptions
{
    public const string SectionName = "VitalStream:Setup";

    /// <summary>
    /// Gets or sets where the setup token of an unclaimed instance is written. It should be on a volume only the operator
    /// can read; the log shows only this path.
    /// </summary>
    public string TokenFile { get; set; } = "/var/lib/vitalstream/setup-token";
}
