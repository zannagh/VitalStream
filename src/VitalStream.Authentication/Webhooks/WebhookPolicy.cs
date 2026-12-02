// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Webhooks;

public static class WebhookPolicy
{
    /// <summary>The most webhooks an account can have.</summary>
    public const int MaxPerAccount = 10;

    /// <summary>The longest expiry an owner can choose; without one a webhook does not expire.</summary>
    public const int MaxLifetimeDays = 3650;

    public const int MaxUrlLength = 2048;

    /// <summary>The expiry of a webhook that does not expire.</summary>
    public static readonly DateTimeOffset NoExpiry = new(9999, 1, 1, 0, 0, 0, TimeSpan.Zero);
}
