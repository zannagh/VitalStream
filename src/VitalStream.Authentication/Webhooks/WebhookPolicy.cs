// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Webhooks;

public static class WebhookPolicy
{
    /// <summary>The most webhooks an account can have.</summary>
    public const int MaxPerAccount = 10;

    /// <summary>A webhook's key material is refused after this long; a new secret starts it again.</summary>
    public const int LifetimeDays = 365;

    public const int MaxUrlLength = 2048;
}
