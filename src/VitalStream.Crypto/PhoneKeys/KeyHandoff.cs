// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Hpke;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// The server's keys sealed to the phone at the move to phone keys (docs/phone-keys.md): the old identity key's seed and
/// every epoch of every group key, HPKE to the phone's one-time X25519 key with <see cref="KeyHandoffContext"/> as info.
/// The server held these keys anyway; the phone checks them against its pin and the last server manifest before it uses
/// them. Payload: <c>canon(identity_seed, canon(name, group_epoch, private_key, …))</c>, names ascending, epochs ascending
/// within a name.
/// </summary>
public static class KeyHandoff
{
    private const int KeySize = 32;

    /// <summary>Seals the handoff to <paramref name="phoneKey"/>.</summary>
    /// <exception cref="ArgumentException">
    /// A key is not 32 bytes, an epoch is below 1, or the groups are not in order.
    /// </exception>
    public static HpkeSealed Seal(
        PublicKey phoneKey,
        KeyHandoffContext context,
        ReadOnlySpan<byte> identitySeed,
        IReadOnlyList<HandoffGroupKey> groups)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Vs1Hpke.Seal(phoneKey, context.ToHpkeInfo(), [], Payload(identitySeed, groups));
    }

    /// <summary>Seals with a caller-chosen ephemeral key. Only test vectors use this.</summary>
    internal static HpkeSealed Seal(
        PublicKey phoneKey,
        KeyHandoffContext context,
        ReadOnlySpan<byte> identitySeed,
        IReadOnlyList<HandoffGroupKey> groups,
        Key ephemeral) =>
        Vs1Hpke.Seal(phoneKey, context.ToHpkeInfo(), [], Payload(identitySeed, groups), ephemeral);

    internal static byte[] Payload(ReadOnlySpan<byte> identitySeed, IReadOnlyList<HandoffGroupKey> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        if (identitySeed.Length != KeySize)
        {
            throw new ArgumentException("The identity seed must be 32 bytes.", nameof(identitySeed));
        }

        var list = new CanonicalWriter();
        HandoffGroupKey? previous = null;
        foreach (var group in groups)
        {
            var ordered = previous is null || Order(previous, group) < 0;
            if (!ordered || group.GroupEpoch < 1 || group.PrivateKey.Length != KeySize || group.Group.Length == 0)
            {
                throw new ArgumentException(
                    "Group keys must be 32 bytes, epochs at least 1, in order, nothing twice.",
                    nameof(groups));
            }

            list.Add(group.Group).Add(group.GroupEpoch).Add(group.PrivateKey);
            previous = group;
        }

        return new CanonicalWriter().Add(identitySeed).Add(list.ToArray()).ToArray();
    }

    private static int Order(HandoffGroupKey a, HandoffGroupKey b)
    {
        var byName = string.CompareOrdinal(a.Group, b.Group);
        return byName != 0 ? byName : a.GroupEpoch.CompareTo(b.GroupEpoch);
    }
}
