// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Apple;

/// <summary>When an Apple notification (or its event) was acted on; see <see cref="AppleNotificationLog"/>.</summary>
public sealed class SeenNotification
{
    public DateTimeOffset SeenAt { get; set; }
}
