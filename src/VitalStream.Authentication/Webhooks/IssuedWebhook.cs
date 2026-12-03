// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Webhooks;

/// <summary>A webhook just made, with its secret, which is shown once.</summary>
public sealed record IssuedWebhook(Guid Id, string Secret, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(IssuedWebhook);
}
