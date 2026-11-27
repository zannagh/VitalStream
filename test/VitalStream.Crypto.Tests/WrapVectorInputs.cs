// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;
using NSec.Cryptography;
using VitalStream.Crypto.Devices;
using VitalStream.Crypto.Hpke;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Crypto.Tests;

/// <summary>Reads one wrap of <c>vs1/wraps.json</c> as flat string fields, optionally with a must-fail change applied, and opens it.</summary>
internal sealed class WrapVectorInputs
{
    private readonly Dictionary<string, string> fields;

    public WrapVectorInputs(JsonElement wrap, JsonElement? change = null)
    {
        fields = wrap.EnumerateObject()
            .Where(p => p.Value.ValueKind == JsonValueKind.String)
            .ToDictionary(p => p.Name, p => p.Value.GetString()!);
        foreach (var p in change?.EnumerateObject() ?? Enumerable.Empty<JsonProperty>())
        {
            fields[p.Name] = p.Value.GetString()!;
        }
    }

    public WrapHeader Header => new(Guid("user_id"), Guid("wrap_id"), Long("key_epoch"));

    public WrappedKey Wrapped(bool withSalt) => new(withSalt ? Hex("salt") : null, Hex("nonce"), Hex("ciphertext"));

    public string Text(string name) => fields[name];

    public byte[] Hex(string name) => Convert.FromHexString(fields[name]);

    public Guid Guid(string name) => System.Guid.Parse(fields[name]);

    public long Long(string name) => long.Parse(fields[name], CultureInfo.InvariantCulture);

    public KdfParameters Kdf() => new(Long("memory_kib"), Long("iterations"), (int)Long("parallelism"));

    public Pepper Pepper() => Wraps.Pepper.FromBytes(Text("pepper_id"), Hex("pepper"));

    public RootSealSlot Slot() => Text("target") == RootSealSlot.IdentityTarget
        ? RootSealSlot.Identity(Guid("user_id"), Long("key_epoch"))
        : RootSealSlot.Group(Guid("user_id"), Long("key_epoch"), Text("target"), Long("group_epoch"));

    /// <summary>Opens the wrap the way production code does and disposes the result.</summary>
    public void Open(string wrap)
    {
        switch (wrap)
        {
            case "passphrase":
                using (var pepper = Pepper())
                {
                    RootKeyWraps.UnwrapWithPassphrase(Header, Text("passphrase"), Kdf(), pepper, Wrapped(withSalt: true)).Dispose();
                }

                break;
            case "recovery" or "passphrase_as_recovery":
                using (var code = RecoveryCode.FromBytes(Hex("code")))
                {
                    RootKeyWraps.UnwrapWithRecoveryCode(Header, code, Wrapped(withSalt: false)).Dispose();
                }

                break;
            case "credential":
                CredentialWraps.UnwrapGroupKey(Header, Hex("secret"), Guid("credential_id"), Text("group"), Long("group_epoch"), Wrapped(withSalt: false)).Dispose();
                break;
            case "device":
                using (var deviceKey = Key.Import(KeyAgreementAlgorithm.X25519, Hex("device_private_key"), KeyBlobFormat.RawPrivateKey))
                {
                    DeviceSeal.Open(deviceKey, new DeviceSealContext(Guid("user_id"), Guid("device_id"), Guid("item_id")), new HpkeSealed(Hex("enc"), Hex("ciphertext")));
                }

                break;
            default:
                OpenSeal();
                break;
        }
    }

    private void OpenSeal()
    {
        using var rootKey = RootKey.FromBytes(Hex("root_key"));
        using Key opened = rootKey.OpenPrivateKey(Slot(), Hex("sealed"));
    }
}
