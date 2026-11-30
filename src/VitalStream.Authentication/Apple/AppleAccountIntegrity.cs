// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Crypto;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Tags and checks the fields that make an Apple link sign someone in, <c>canon("VS1", "apple-row", id, user_id,
/// subject, linked_at_ms)</c>, under the pepper-derived row key (<see cref="CredentialRowMac"/>; the first field keeps
/// the tag apart from other row tags under the same key). A link someone added or moved in the database fails the check,
/// so its Apple identity signs nobody in. The email fields are informational and stay outside the tag.
/// </summary>
public sealed class AppleAccountIntegrity(InstanceKeys instance)
{
    public byte[] Tag(AppleAccount account) => CredentialRowMac.Compute(instance.Pepper, Fields(account));

    public bool Verify(AppleAccount account) =>
        account.RowMac is { } mac && CredentialRowMac.Matches(instance.Pepper, Fields(account), mac);

    public override string ToString() => nameof(AppleAccountIntegrity);

    private static byte[] Fields(AppleAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add("apple-row")
            .Add(account.Id)
            .Add(account.UserId)
            .Add(account.Subject)
            .Add(account.LinkedAt.ToUnixTimeMilliseconds())
            .ToArray();
    }
}
