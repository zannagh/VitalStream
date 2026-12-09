// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.CredentialGrants;

/// <summary>
/// An API reader or webhook key as the phone lists it to re-approve: its receiver key (whose eight words the owner compares
/// with the client tool), the groups a grant must cover (all of them for a webhook), and where it stands: <c>pausedFor</c>
/// is <c>move</c>, <c>key-change</c> or <c>ended-by-phone</c> while it waits for a grant. <c>grant</c> is the signed grant
/// stored for it, if any: the phone checks it against its own manifest before it lets a new grant read more or longer.
/// <c>madeBy</c> names the management key that made a webhook (an agent, not the owner), and <c>madeByRevoked</c> says
/// that key was revoked since: the phone says both before the owner approves.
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
    byte[]? Grant,
    DateTimeOffset ExpiresAt,
    string? MadeBy = null,
    bool MadeByRevoked = false)
{
    public override string ToString() => nameof(CredentialForPhone);
}
