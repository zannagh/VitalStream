// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Webhooks;

namespace VitalStream.Client.Management;

/// <summary>A new webhook or a new secret. The secret is shown once: move it into the receiver's secret store.</summary>
public sealed record CreatedWebhook(Guid Id, WebhookSecret Secret, DateTimeOffset? ExpiresAt, bool AwaitsPhone = false);
