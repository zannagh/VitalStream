// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>A webhook to make, already checked: its name, target, groups and, if it expires, after how many days.</summary>
public sealed record WebhookSpec(string Name, string Url, IReadOnlyList<TypeGroup> Groups, int? LifetimeDays)
{
    public override string ToString() => nameof(WebhookSpec);
}
