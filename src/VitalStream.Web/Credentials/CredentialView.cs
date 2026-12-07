// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.CredentialGrants;
using VitalStream.Core.Entities;

namespace VitalStream.Web.Credentials;

/// <summary>
/// One credential of the account's list; never its secret or key material. <see cref="Stale"/> marks a live credential
/// a full key change or recovery left behind: it no longer authenticates and must be made again. <see cref="Tampered"/> marks a live row that fails the server's integrity tag: it is refused, and
/// is never the basis of a replacement. <see cref="PausedFor"/> is <c>move</c> or <c>key-change</c> while it waits for the
/// phone's re-approval (since <see cref="PausedAt"/>): it reads nothing until then.
/// </summary>
public sealed record CredentialView(
    Guid Id,
    string Name,
    IReadOnlyList<string> Scopes,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? LastUsedAt,
    IReadOnlyList<string> KnownNetworks,
    DateTimeOffset? RevokedAt,
    bool RevokedAsLeaked,
    bool Stale,
    bool Tampered,
    DateTimeOffset? PausedAt = null,
    string? PausedFor = null)
{
    /// <summary>The <see cref="PausedFor"/> name of a pause reason.</summary>
    public static string? NameOf(CredentialPause? reason) => CredentialGrantList.ReasonName(reason);

    public override string ToString() => nameof(CredentialView);
}
