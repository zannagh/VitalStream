// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>What a webhook budget counts.</summary>
public enum WebhookMeter
{
    AttemptsPerMinute,

    BytesPerDay,

    AsksPerMinute,

    /// <summary>New secrets of one webhook.</summary>
    RotationsPerDay,

    /// <summary>Webhooks made and new secrets, of the whole account.</summary>
    IssuesPerDay,
}
