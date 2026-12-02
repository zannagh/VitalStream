// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Webhooks;

/// <summary>The operator's webhook settings.</summary>
public sealed class WebhookOptions
{
    public const string SectionName = "VitalStream:Webhooks";

    /// <summary>Gets or sets a value indicating whether the server delivers webhooks; off, they wait where they are.</summary>
    public bool Deliver { get; set; } = true;
}
