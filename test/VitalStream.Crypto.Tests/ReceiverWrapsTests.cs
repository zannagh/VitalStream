// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Crypto.Tests;

public sealed class ReceiverWrapsTests
{
    [Fact]
    public void AWrap_OpensOnlyForItsReceiverRowGroupAndEpoch()
    {
        using var receiver = Key.Create(KeyAgreementAlgorithm.X25519);
        using var other = Key.Create(KeyAgreementAlgorithm.X25519);
        using var groupKey = GroupKeys.Create();
        var (header, id) = (new WrapHeader(Guid.NewGuid(), Guid.NewGuid(), 1), Guid.NewGuid());

        var wrap = ReceiverWraps.Seal(groupKey, receiver.PublicKey.Export(KeyBlobFormat.RawPublicKey), header, id, "sleep", 2);

        using var opened = ReceiverWraps.Open(receiver, header, id, "sleep", 2, wrap);
        Assert.Equal(GroupKeys.PublicKeyBytes(groupKey), GroupKeys.PublicKeyBytes(opened));
        Assert.Equal((ReceiverWraps.EncapsulatedKeySize, ReceiverWraps.CiphertextSize), (wrap.EncapsulatedKey.Length, wrap.Ciphertext.Length));
        Refused(() => ReceiverWraps.Open(other, header, id, "sleep", 2, wrap));
        Refused(() => ReceiverWraps.Open(receiver, header with { UserId = Guid.NewGuid() }, id, "sleep", 2, wrap));
        Refused(() => ReceiverWraps.Open(receiver, header with { WrapId = Guid.NewGuid() }, id, "sleep", 2, wrap));
        Refused(() => ReceiverWraps.Open(receiver, header with { KeyEpoch = 2 }, id, "sleep", 2, wrap));
        Refused(() => ReceiverWraps.Open(receiver, header, Guid.NewGuid(), "sleep", 2, wrap));
        Refused(() => ReceiverWraps.Open(receiver, header, id, "vitals", 2, wrap));
        Refused(() => ReceiverWraps.Open(receiver, header, id, "sleep", 3, wrap));
    }

    [Fact]
    public void AKeyOfSmallOrder_IsRefused()
    {
        using var groupKey = GroupKeys.Create();
        Refused(() => ReceiverWraps.Seal(groupKey, new byte[32], new WrapHeader(Guid.NewGuid(), Guid.NewGuid(), 1), Guid.NewGuid(), "sleep", 1));
    }

    private static void Refused(Func<object> action) => Assert.ThrowsAny<CryptographicException>(action);
}
