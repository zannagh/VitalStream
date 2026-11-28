// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Binary;
using System.Buffers.Text;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VitalStream.Web.Tests.Identity;

/// <summary>
/// A passkey in memory: answers the server's WebAuthn options as a browser with a platform authenticator would (ES256,
/// attestation "none"). Its settings let a test break one property of the answer at a time.
/// </summary>
internal sealed class SoftwareAuthenticator : IDisposable
{
    private const byte UserPresent = 0x01;
    private const byte UserVerifiedFlag = 0x04;
    private const byte AttestedData = 0x40;

    private readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public byte[] CredentialId { get; } = RandomNumberGenerator.GetBytes(16);

    /// <summary>Gets or sets the user handle: taken from the creation options, returned with every assertion.</summary>
    public byte[]? UserHandle { get; set; }

    public uint Counter { get; set; }

    public bool UserVerified { get; set; } = true;

    public string Origin { get; set; } = TestHost.PublicOrigin;

    public string RpId { get; set; } = "vitalstream.test";

    /// <summary>Gets or sets a COSE key to attest in place of the real one, for malformed-key tests.</summary>
    public byte[]? AttestedKeyOverride { get; set; }

    public static string Encode(byte[] bytes) => Base64Url.EncodeToString(bytes);

    /// <summary>The credential public key as COSE, as the server stores it.</summary>
    public byte[] CosePublicKey()
    {
        var point = key.ExportParameters(false).Q;
        var writer = new CborWriter(CborConformanceMode.Lax);
        writer.WriteStartMap(5);
        writer.WriteInt32(1);
        writer.WriteInt32(2);
        writer.WriteInt32(3);
        writer.WriteInt32(-7);
        writer.WriteInt32(-1);
        writer.WriteInt32(1);
        writer.WriteInt32(-2);
        writer.WriteByteString(point.X!);
        writer.WriteInt32(-3);
        writer.WriteByteString(point.Y!);
        writer.WriteEndMap();
        return writer.Encode();
    }

    /// <summary>The browser's JSON for <c>navigator.credentials.create</c> with these creation options.</summary>
    public JsonObject Create(JsonElement options)
    {
        UserHandle ??= Base64Url.DecodeFromChars(options.GetProperty("user").GetProperty("id").GetString());
        var clientData = ClientData("webauthn.create", options);
        var authData = AuthenticatorData(attested: true);
        var attestation = new CborWriter(CborConformanceMode.Lax);
        attestation.WriteStartMap(3);
        attestation.WriteTextString("fmt");
        attestation.WriteTextString("none");
        attestation.WriteTextString("attStmt");
        attestation.WriteStartMap(0);
        attestation.WriteEndMap();
        attestation.WriteTextString("authData");
        attestation.WriteByteString(authData);
        attestation.WriteEndMap();

        return Credential(new JsonObject
        {
            ["attestationObject"] = Encode(attestation.Encode()),
            ["clientDataJSON"] = Encode(clientData),
        });
    }

    /// <summary>The browser's JSON for <c>navigator.credentials.get</c> with these request options.</summary>
    public JsonObject Get(JsonElement options)
    {
        Counter++;
        var clientData = ClientData("webauthn.get", options);
        var authData = AuthenticatorData(attested: false);
        var signature = key.SignData(
            [.. authData, .. SHA256.HashData(clientData)],
            HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);

        return Credential(new JsonObject
        {
            ["authenticatorData"] = Encode(authData),
            ["clientDataJSON"] = Encode(clientData),
            ["signature"] = Encode(signature),
            ["userHandle"] = UserHandle is null ? null : Encode(UserHandle),
        });
    }

    public void Dispose() => key.Dispose();

    private JsonObject Credential(JsonObject response) => new()
    {
        ["id"] = Encode(CredentialId),
        ["rawId"] = Encode(CredentialId),
        ["type"] = "public-key",
        ["response"] = response,
        ["clientExtensionResults"] = new JsonObject(),
    };

    private byte[] ClientData(string type, JsonElement options)
    {
        var json = new JsonObject
        {
            ["type"] = type,
            ["challenge"] = options.GetProperty("challenge").GetString(),
            ["origin"] = Origin,
            ["crossOrigin"] = false,
        };
        return Encoding.UTF8.GetBytes(json.ToJsonString());
    }

    private byte[] AuthenticatorData(bool attested)
    {
        var flags = (byte)(UserPresent | (UserVerified ? UserVerifiedFlag : 0) | (attested ? AttestedData : 0));
        var counter = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(counter, Counter);
        byte[] data = [.. SHA256.HashData(Encoding.UTF8.GetBytes(RpId)), flags, .. counter];
        if (!attested)
        {
            return data;
        }

        var length = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)CredentialId.Length);
        return [.. data, .. new byte[16], .. length, .. CredentialId, .. AttestedKeyOverride ?? CosePublicKey()];
    }
}
