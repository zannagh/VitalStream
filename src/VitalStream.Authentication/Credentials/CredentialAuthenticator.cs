// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Checks a presented API credential: one lookup by id across accounts, then the verifier
/// <c>HKDF(secret, "verify", id)</c> compared in constant time. The row is trusted only if its integrity tag
/// (<see cref="CredentialIntegrity"/>) holds, so a row a database writer made, revived or widened is refused. A
/// credential made under an earlier account key epoch is stale (a full key change or recovery left it behind) and is
/// refused too. The verifier is kept after revocation, so a revoked, expired or stale credential with the right secret
/// and one with a wrong secret are all refused (not unknown), and their failures count against that credential. An
/// unknown id still costs one HKDF, so the answer takes about as long either way.
/// </summary>
public sealed class CredentialAuthenticator(BoundContextFactory contexts, CredentialIntegrity integrity, ManifestAnchors anchors, TimeProvider time)
{
    private static readonly byte[] NoVerifier = new byte[CredentialWraps.VerifierSize];

    /// <summary>Checks an API credential for data and write endpoints; a management key is refused.</summary>
    public Task<CredentialAuthResult> AuthenticateAsync(Guid credentialId, byte[] secret, CancellationToken cancellationToken) =>
        AuthenticateAsync(credentialId, secret, management: false, cancellationToken);

    /// <summary>Checks a management key when <paramref name="management"/> is set, else an API credential; never one for the other.</summary>
    public async Task<CredentialAuthResult> AuthenticateAsync(Guid credentialId, byte[] secret, bool management, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(secret);
        await using var lookup = contexts.For(null);
        var found = await lookup.ApiCredentials.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Id == credentialId)
            .Select(c => new
            {
                Credential = c,
                AccountEpoch = lookup.Users.IgnoreQueryFilters().Where(u => u.Id == c.UserId).Select(u => (int?)u.KeyEpoch).FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            CredentialWraps.VerifierMatches(secret, credentialId, NoVerifier);
            return CredentialAuthResult.Unknown;
        }

        var credential = found.Credential;
        var matches = CredentialWraps.VerifierMatches(secret, credentialId, credential.Verifier);

        // The account's epoch must also be the anchored one, so a users row put back from a backup (an older epoch) does
        // not bring credentials stopped by a key change back to life.
        var epochHolds = found.AccountEpoch == credential.KeyEpoch && (anchors.AnchoredKeyEpoch(credential.UserId) ?? credential.KeyEpoch) == credential.KeyEpoch;
        var live = credential.RevokedAt is null && time.GetUtcNow() < credential.ExpiresAt && epochHolds;

        // A deleted account's rows put back from a backup authenticate nothing (its tombstone in the anchor).
        // Refused too when the anchor file is lost (what it knows of revocations is gone) or lists the credential as revoked.
        var anchored = !anchors.IsLost && !anchors.IsCredentialRevoked(credential.UserId, credential.Id);

        // A webhook's key material is no API credential (its stored verifier is random too, so nothing matches it).
        var outcome = matches && live && !CredentialScopes.IsHook(credential.Scopes)
            && CredentialScopes.IsManagement(credential.Scopes) == management && anchored && integrity.Verify(credential) && !anchors.IsDeleted(credential.UserId)
            ? CredentialAuthOutcome.Accepted
            : CredentialAuthOutcome.Refused;
        return new CredentialAuthResult(outcome, credential);
    }
}
