// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.CredentialGrants;

/// <summary>
/// An API reader or webhook key as the phone lists it to re-approve: its receiver key (whose eight words the owner compares
/// with the client tool), the groups a grant must cover (all of them for a webhook), and where it stands: <c>pausedFor</c>
/// is <c>move</c> or <c>key-change</c> while it waits for a grant.
/// </summary>
public sealed record CredentialForPhone(
    Guid Id,
    string Name,
    string Kind,
    IReadOnlyList<string> Groups,
    byte[] PublicKey,
    string? WebhookUrl,
    DateTimeOffset? PausedAt,
    string? PausedFor,
    DateTimeOffset? ApprovedAt,
    DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(CredentialForPhone);
}
