// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>Credential revocations kept in the anchor file, outside Postgres.</summary>
public sealed partial class ManifestAnchors
{
    /// <summary>
    /// Records that the credential is revoked, with its expiry; entries past their expiry are forgotten with the same
    /// write. Call before the revoking row commits. Throws <see cref="IOException"/> when the file cannot be written
    /// durably, so a revocation is never reported that the anchor does not hold.
    /// </summary>
    public void RevokeCredential(Guid userId, Guid credentialId, DateTimeOffset expiresAt, DateTimeOffset now) =>
        ChangeOrAdd(
            userId,
            _ => true,
            entry =>
            {
                foreach (var gone in entry.RevokedCredentials.Where(e => e.Value <= now).Select(e => e.Key).ToList())
                {
                    entry.RevokedCredentials.Remove(gone);
                }

                if (expiresAt > now)
                {
                    entry.RevokedCredentials[credentialId] = expiresAt;
                }
            });

    /// <summary>
    /// The account's key epoch as the anchor vouches for it: that of its newest committed server manifest; for an account
    /// set up with phone keys, which never had one, 0 (the epoch its row starts at and keeps) while the anchor holds its
    /// committed phone chain; null otherwise.
    /// </summary>
    public long? AnchoredKeyEpoch(Guid userId)
    {
        lock (gate)
        {
            var entry = Load().GetValueOrDefault(userId);
            return entry?.Committed?.KeyEpoch ?? (entry?.PhoneCommitted is not null ? 0 : null);
        }
    }

    /// <summary>Whether the credential of this account was revoked through this server (and has not expired since).</summary>
    public bool IsCredentialRevoked(Guid userId, Guid credentialId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId)?.RevokedCredentials.TryGetValue(credentialId, out var expiresAt) == true
                && expiresAt > time.GetUtcNow();
        }
    }
}
