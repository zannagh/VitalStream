// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using NSec.Cryptography;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Hpke;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>A receiver's key pair, which the tests hold and the server never sees.</summary>
internal sealed class ReceiverKey
{
    private readonly Key key = Key.Create(KeyAgreementAlgorithm.X25519, new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport });

    /// <summary>Gets the key pair of tests that need only one.</summary>
    public static ReceiverKey Shared { get; } = new();

    public static string PublicText => Shared.Text;

    public string Text => Convert.ToBase64String(key.PublicKey.Export(KeyBlobFormat.RawPublicKey));

    public string PrivateText => Convert.ToBase64String(key.Export(KeyBlobFormat.RawPrivateKey));

    public byte[] PublicBytes => Convert.FromBase64String(Text);

    public Key Open(KeyWrap wrap) => Open(
        new WrapHeader(wrap.UserId, wrap.Id, wrap.KeyEpoch), wrap.CredentialId!.Value, TypeGroupNames.NameOf(wrap.Group!.Value), wrap.GroupEpoch!.Value,
        wrap.Nonce, wrap.Ciphertext);

    public Key Open(WrapHeader header, Guid credentialId, string group, long epoch, byte[] enc, byte[] ciphertext, bool exportable = false) =>
        ReceiverWraps.Open(key, header, credentialId, group, epoch, new HpkeSealed(enc, ciphertext), exportable);
}
