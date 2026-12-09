// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Management;

/// <summary>The answer to create and rotate, as it arrives. A management key never makes a hook that waits for the phone.</summary>
internal sealed record CreatedWebhookBody(Guid Id, string Secret, DateTimeOffset? ExpiresAt, bool AwaitsPhone);
