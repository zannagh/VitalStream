// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Management;

/// <summary>A webhook to create.</summary>
/// <param name="Name">Shown on the Webhooks page.</param>
/// <param name="Url">An https address.</param>
/// <param name="ReceiverPublicKey">The receiver's public key in base64 (<see cref="Records.ReceiverKey.PublicKey"/>).</param>
/// <param name="Groups">Only the groups the receiver needs.</param>
public sealed record WebhookSpec(string Name, string Url, string ReceiverPublicKey, IReadOnlyList<string> Groups)
{
    /// <summary>Gets the expiry in days; none when null.</summary>
    public int? ExpiresInDays { get; init; }

    /// <summary>Gets which location records it gets (visit, move, track, workout); the server's default when null.</summary>
    public IReadOnlyList<string>? LocationEvents { get; init; }

    /// <summary>Gets how long a message may wait for more track points, 0 to 30 minutes.</summary>
    public int? CollectMinutes { get; init; }
}
