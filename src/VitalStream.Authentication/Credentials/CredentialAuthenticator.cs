// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Checks a presented API credential: one lookup by id across accounts, then the verifier
/// <c>HKDF(secret, "verify", id)</c> compared in constant time. The verifier is kept after revocation, so a revoked or
/// expired credential with the right secret and one with a wrong secret are both refused (not unknown), and their
/// failures count against that credential.
/// </summary>
public sealed class CredentialAuthenticator(BoundContextFactory contexts, TimeProvider time)
{
    public async Task<CredentialAuthResult> AuthenticateAsync(Guid credentialId, byte[] secret, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(secret);
        await using var lookup = contexts.For(null);
        var credential = await lookup.ApiCredentials.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == credentialId, cancellationToken);
        if (credential is null)
        {
            return CredentialAuthResult.Unknown;
        }

        var live = credential.RevokedAt is null && time.GetUtcNow() < credential.ExpiresAt;
        var outcome = CredentialWraps.VerifierMatches(secret, credentialId, credential.Verifier) && live
            ? CredentialAuthOutcome.Accepted
            : CredentialAuthOutcome.Refused;
        return new CredentialAuthResult(outcome, credential);
    }
}
