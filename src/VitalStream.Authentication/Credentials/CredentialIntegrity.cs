// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Crypto;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Tags and checks the fields that authorise a credential or are shown for it, <c>canon("VS1", "credential-row", id,
/// user_id, name, verifier, scope count, scopes..., expires_at, revoked, key_epoch)</c> (the name goes to the phone as the
/// consumer of its writes), under a key derived from the instance pepper
/// (<see cref="CredentialRowMac"/>). Someone who can write the database but not read the key file cannot make a
/// credential, revive a revoked one, extend its expiry or widen its scopes: the row fails the check and is refused.
/// The escrow key, the hash of an escrowed access key and the issuing management key are covered where present.
/// Use time, networks and the leaked mark are bookkeeping and stay outside the tag. Replacing the pepper invalidates
/// every credential (they must be made again).
/// </summary>
public sealed class CredentialIntegrity(InstanceKeys instance)
{
    public byte[] Tag(ApiCredential credential) => CredentialRowMac.Compute(instance.Pepper, Fields(credential));

    public bool Verify(ApiCredential credential) =>
        credential.RowMac is { } mac && CredentialRowMac.Matches(instance.Pepper, Fields(credential), mac);

    public override string ToString() => nameof(CredentialIntegrity);

    private static byte[] Fields(ApiCredential credential)
    {
        ArgumentNullException.ThrowIfNull(credential);
        var writer = new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add("credential-row")
            .Add(credential.Id)
            .Add(credential.UserId)
            .Add(credential.Name)
            .Add(credential.Verifier)
            .Add(credential.Scopes.Length);
        foreach (var scope in credential.Scopes)
        {
            writer.Add(scope);
        }

        writer
            .Add(credential.ExpiresAt.ToUnixTimeMilliseconds())
            .Add(credential.RevokedAt is null ? 0 : 1)
            .Add(credential.KeyEpoch);

        // Only webhook and management keys have these; other rows keep the tag they always had.
        if (credential.EscrowPublicKey is not null || credential.SealedKeyHash is not null || credential.IssuedBy is not null)
        {
            writer.Add(credential.EscrowPublicKey ?? []).Add(credential.SealedKeyHash ?? []).Add(credential.IssuedBy ?? Guid.Empty);
        }

        return writer.ToArray();
    }
}
