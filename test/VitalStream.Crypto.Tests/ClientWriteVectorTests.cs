// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Writes;

namespace VitalStream.Crypto.Tests;

/// <summary><c>test/vectors/vs1/client-write.json</c>: a write client's own signature over a write it asks for.</summary>
public sealed class ClientWriteVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/client-write.json");

    public static TheoryData<string> Entries(string list)
    {
        var data = new TheoryData<string>();
        foreach (var entry in Vectors.GetProperty(list).EnumerateArray())
        {
            data.Add(entry.Text("name"));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Entries), "accepted")]
    public void Accepted_BuildsTheMessage_SignsToTheSameBytes_AndVerifies(string name)
    {
        var entry = Entry("accepted", name);
        var message = Message(entry);
        using var client = SigningKeys.FromSeed(Vectors.Hex("client_seed"));

        Assert.Equal(entry.Hex("message"), message);
        Assert.Equal(entry.Hex("signature"), ClientWriteSignature.Sign(client, message));
        Assert.True(ClientWriteSignature.IsValid(Vectors.Hex("client_public_key"), message, SignedAt(entry), entry.Hex("signature"), At(entry)));
    }

    [Theory]
    [MemberData(nameof(Entries), "refused")]
    public void Refused_DoesNotVerify(string name)
    {
        var entry = Entry("refused", name);

        Assert.False(ClientWriteSignature.IsValid(Vectors.Hex("client_public_key"), Message(entry), SignedAt(entry), entry.Hex("signature"), At(entry)));
    }

    [Theory]
    [MemberData(nameof(Entries), "not_signable")]
    public void ANonFiniteValue_IsNeverSigned(string name)
    {
        var entry = Entry("not_signable", name);
        var value = double.Parse(entry.Text("value"), CultureInfo.InvariantCulture);
        var write = new ClientWrite(Guid.NewGuid(), Guid.NewGuid(), "k", "HKQuantityTypeIdentifierBodyMass", 1, 1, value, "kg", null, 1);

        Assert.False(double.IsFinite(value));
        Assert.Throws<ArgumentException>(() => ClientWriteSignature.CreateMessage(write));
    }

    [Fact]
    public void TheSigningKey_HasThePublishedWords_UnderItsOwnRole()
    {
        var key = Vectors.Hex("client_public_key");
        var fingerprint = SigningKeys.Fingerprint(SigningKeys.ApiSignerRole, key);

        Assert.Equal(Vectors.Hex("client_fingerprint"), fingerprint);
        Assert.Equal(Vectors.GetProperty("client_words").EnumerateArray().Select(w => w.GetString()), FingerprintWords.For(fingerprint));
        Assert.NotEqual(fingerprint, SigningKeys.Fingerprint(SigningKeys.ApiReceiverRole, key));
    }

    [Fact]
    public void ASignatureOutsideTheWindow_IsRefused()
    {
        var entry = Entry("accepted", "a weigh-in");
        var late = At(entry) + ClientWriteSignature.Window + TimeSpan.FromMilliseconds(1);

        Assert.False(ClientWriteSignature.IsValid(Vectors.Hex("client_public_key"), Message(entry), SignedAt(entry), entry.Hex("signature"), late));
    }

    private static byte[] Message(JsonElement entry)
    {
        var (user, credential, key) = (Guid.Parse(entry.Text("user_id")), Guid.Parse(entry.Text("credential_id")), entry.Text("idempotency_key"));
        if (entry.Text("operation") == "delete")
        {
            return ClientWriteSignature.DeleteMessage(user, credential, key, Guid.Parse(entry.Text("sample_uuid")), SignedAt(entry));
        }

        var unit = entry.GetProperty("unit");
        var cycle = entry.GetProperty("cycle_start");
        return ClientWriteSignature.CreateMessage(new ClientWrite(
            user, credential, key, entry.Text("type"), Number(entry, "start_us"), Number(entry, "end_us"),
            entry.GetProperty("value").GetDouble(), unit.ValueKind == JsonValueKind.Null ? null : unit.GetString(),
            cycle.ValueKind == JsonValueKind.Null ? null : cycle.GetBoolean(), SignedAt(entry)));
    }

    private static JsonElement Entry(string list, string name) =>
        Vectors.GetProperty(list).EnumerateArray().Single(e => e.Text("name") == name);

    private static long SignedAt(JsonElement entry) => Number(entry, "signed_at_ms");

    private static DateTimeOffset At(JsonElement entry) => DateTimeOffset.FromUnixTimeMilliseconds(SignedAt(entry));

    private static long Number(JsonElement element, string name) => long.Parse(element.Text(name), CultureInfo.InvariantCulture);
}
