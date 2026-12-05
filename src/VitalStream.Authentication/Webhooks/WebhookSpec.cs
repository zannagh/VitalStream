// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>A webhook to make, already checked: its name, target, receiver's public key, groups and, if it expires, after how many days.</summary>
public sealed record WebhookSpec(string Name, string Url, byte[] PublicKey, IReadOnlyList<TypeGroup> Groups, int? LifetimeDays)
{
    /// <summary>Gets the management key that chose the public key; null when the owner did.</summary>
    public Guid? PublicKeyFrom { get; init; }

    /// <summary>Gets which location records it sends (see <see cref="WebhookLocationEvents"/>).</summary>
    public IReadOnlyList<string> LocationEvents { get; init; } = WebhookLocationEvents.Default;

    /// <summary>Gets how many minutes records are collected before a message goes.</summary>
    public int CollectMinutes { get; init; }

    public override string ToString() => nameof(WebhookSpec);
}
