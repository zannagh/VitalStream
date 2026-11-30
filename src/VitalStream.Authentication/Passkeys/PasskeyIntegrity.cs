// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Crypto;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Passkeys;

/// <summary>
/// Tags and checks the fields that make a passkey sign someone in, <c>canon("VS1", "passkey-row", id, user_id,
/// credential_id, public_key, created_at_ms)</c>, under the pepper-derived row key (<see cref="CredentialRowMac"/>; the
/// first field keeps the tag apart from credential row tags under the same key). A passkey row someone added or changed
/// in the database fails the check, so its authenticator signs nobody in. The sign count changes with every sign-in and
/// stays outside the tag; it only guards against cloned authenticators.
/// </summary>
public sealed class PasskeyIntegrity(InstanceKeys instance)
{
    public byte[] Tag(Passkey passkey) => CredentialRowMac.Compute(instance.Pepper, Fields(passkey));

    public bool Verify(Passkey passkey) =>
        passkey.RowMac is { } mac && CredentialRowMac.Matches(instance.Pepper, Fields(passkey), mac);

    public override string ToString() => nameof(PasskeyIntegrity);

    private static byte[] Fields(Passkey passkey)
    {
        ArgumentNullException.ThrowIfNull(passkey);
        return new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add("passkey-row")
            .Add(passkey.Id)
            .Add(passkey.UserId)
            .Add(passkey.CredentialId)
            .Add(passkey.PublicKey)
            .Add(passkey.CreatedAt.ToUnixTimeMilliseconds())
            .ToArray();
    }
}
