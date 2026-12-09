// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Net;
using System.Text.Json;
using NSec.Cryptography;
using VitalStream.Client.Api;
using VitalStream.Client.Records;
using VitalStream.Client.Writes;

namespace VitalStream.Client.Tests;

/// <summary>
/// <c>vs1/client-write.json</c> for the client: it builds the published messages, signs them to the published bytes,
/// prints the signing key's words under <c>api-signer</c>, never signs a value that is not finite, and with a signing key
/// sends every write and deletion signed.
/// </summary>
public sealed class ClientWriteTests
{
    private const string SampleAnswer =
        """{"id":"00000000-0000-4000-8000-0000000000aa","operation":"create","type":"HKQuantityTypeIdentifierBodyMass","tier":"standard","status":"pending","createdAt":"2026-01-01T00:00:00Z","expiresAt":"2026-01-02T00:00:00Z","appliedAt":null,"verified":false,"sampleUuid":null}""";

    private static readonly JsonElement Vector = Vectors.Load("vs1/client-write.json");

    private static readonly Guid UserId = Guid.Parse("00000000-0000-4000-8000-000000000001");

    private static readonly Guid CredentialId = Guid.Parse("00000000-0000-4000-8000-0000000000e2");

    [Fact]
    public void EveryAcceptedEntry_IsBuiltAndSignedToThePublishedBytes()
    {
        using var key = ClientSigningKey.FromSeed(Vector.Hex("client_seed"));
        Assert.Equal(Vector.Hex("client_public_key"), key.PublicKeyBytes);
        foreach (var entry in Vector.GetProperty("accepted").EnumerateArray())
        {
            var message = Message(entry);

            Assert.Equal(entry.Hex("message"), message);
            Assert.Equal(entry.Hex("signature"), key.Sign(message));
        }
    }

    [Fact]
    public void TheSigningKey_PrintsItsWordsUnderItsOwnRole_AndAValueThatIsNotFiniteIsNeverSigned()
    {
        using var key = ClientSigningKey.Parse(Convert.ToBase64String(Vector.Hex("client_seed")));

        Assert.Equal(Vector.GetProperty("client_words").EnumerateArray().Select(w => w.GetString()), key.Words);
        foreach (var entry in Vector.GetProperty("not_signable").EnumerateArray())
        {
            var value = double.Parse(entry.Text("value"), CultureInfo.InvariantCulture);
            Assert.Throws<ArgumentOutOfRangeException>(() => WriteSignature.Create(UserId, CredentialId, new WriteRequest("k", "t", 1, 1, value), 1));
        }
    }

    [Fact]
    public async Task WithASigningKey_WritesAndDeletionsGoOutSigned()
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(1_796_000_000_000);
        var headers = new List<(string? At, string? Signature)>();
        var server = new FakeServer((request, _) =>
        {
            headers.Add((Header(request, "VitalStream-Signed-At"), Header(request, "VitalStream-Signature")));
            return (HttpStatusCode.Accepted, SampleAnswer);
        });
        using var key = ClientSigningKey.FromSeed(Vector.Hex("client_seed"));
        var options = new VitalStreamClientOptions { SigningKey = key, Time = new FixedTime(now) };
        var token = $"vs_{CredentialId:N}_{new string('a', 43)}";
        var client = new VitalStreamClient(
            server.Client(), new Uri(FakeServer.Origin), ApiCredential.Parse(token), ReceiverKey.Generate(), UserId, options);
        var request = new WriteRequest("weigh-in-1", "HKQuantityTypeIdentifierBodyMass", 1_795_990_000_000_000, 1_795_990_000_000_000, 72.5, "kg");

        await client.WriteAsync(request);
        var sample = Guid.NewGuid();
        await client.DeleteSampleAsync(sample);

        var body = JsonSerializer.Deserialize<JsonElement>(server.Requests[0].Body!);
        Assert.Equal(now.ToUnixTimeMilliseconds(), body.GetProperty("signedAtMs").GetInt64());
        var written = WriteSignature.Create(UserId, CredentialId, request, now.ToUnixTimeMilliseconds());
        Assert.True(Verify(key, written, body.GetProperty("signature").GetBytesFromBase64()));
        var (at, signature) = headers[1];
        Assert.Equal(now.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture), at);
        var deleted = WriteSignature.Delete(UserId, CredentialId, "delete:" + sample.ToString("N"), sample, now.ToUnixTimeMilliseconds());
        Assert.True(Verify(key, deleted, Convert.FromBase64String(signature!)));
    }

    private static bool Verify(ClientSigningKey key, byte[] message, byte[] signature) =>
        SignatureAlgorithm.Ed25519.Verify(PublicKey.Import(SignatureAlgorithm.Ed25519, key.PublicKeyBytes, KeyBlobFormat.RawPublicKey), message, signature);

    private static string? Header(HttpRequestMessage request, string name) =>
        request.Headers.TryGetValues(name, out var values) ? values.Single() : null;

    private static byte[] Message(JsonElement entry)
    {
        var (user, credential, key) = (Guid.Parse(entry.Text("user_id")), Guid.Parse(entry.Text("credential_id")), entry.Text("idempotency_key"));
        var at = long.Parse(entry.Text("signed_at_ms"), CultureInfo.InvariantCulture);
        if (entry.Text("operation") == "delete")
        {
            return WriteSignature.Delete(user, credential, key, Guid.Parse(entry.Text("sample_uuid")), at);
        }

        var unit = entry.GetProperty("unit");
        var cycle = entry.GetProperty("cycle_start");
        var request = new WriteRequest(
            key, entry.Text("type"), long.Parse(entry.Text("start_us"), CultureInfo.InvariantCulture), long.Parse(entry.Text("end_us"), CultureInfo.InvariantCulture),
            entry.GetProperty("value").GetDouble(), unit.ValueKind == JsonValueKind.Null ? null : unit.GetString(),
            cycle.ValueKind == JsonValueKind.Null ? null : cycle.GetBoolean());
        return WriteSignature.Create(user, credential, request, at);
    }
}
