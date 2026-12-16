// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NSec.Cryptography;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Devices;
using VitalStream.Crypto.Hpke;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Payload;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Api;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Writes;

/// <summary>An unlocked account with a paired phone whose key the test holds, and write requests with synthetic values.</summary>
internal sealed class WriteFlows : IAsyncDisposable
{
    public const string BodyMass = "HKQuantityTypeIdentifierBodyMass";

    public const string HeartRate = "HKQuantityTypeIdentifierHeartRate";

    public const string Glucose = "HKQuantityTypeIdentifierBloodGlucose";

    public const string Insulin = "HKQuantityTypeIdentifierInsulinDelivery";

    // The account's phone and what it has listed, on an account made by phone setup; null on a server-keyed one.
    private readonly ApiAccount? account;

    private WriteFlows(IdentityHost host, Guid userId, Browser browser, SyntheticPhone phone, Key deviceKey, ApiAccount? account = null)
    {
        (Host, UserId, Browser, Phone, DeviceKey, this.account) = (host, userId, browser, phone, deviceKey, account);
    }

    public IdentityHost Host { get; }

    public Guid UserId { get; }

    public Browser Browser { get; }

    public SyntheticPhone Phone { get; }

    public Key DeviceKey { get; }

    public long NowUs => Host.Clock.Now.ToUnixTimeMilliseconds() * 1000;

    public static async Task<WriteFlows> StartAsync(IdentityHost host, bool pairPhone = true)
    {
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var key = GroupKeys.Create();
        var phone = pairPhone ? await SyntheticPhone.SeededAsync(host, userId, key) : SyntheticPhone.Unenrolled(host);
        return new WriteFlows(host, userId, browser, phone, key);
    }

    /// <summary>
    /// An account made by phone setup whose setup phone holds its keys and gets the writes, sealed to
    /// <see cref="DeviceKey"/>; its write clients sign their writes under a write grant the phone gave.
    /// </summary>
    public static async Task<WriteFlows> PhoneKeyedAsync(IdentityHost host)
    {
        var key = GroupKeys.Create();
        var (userId, browser, phone, genesis) = await PhoneSetupFlows.ReadyAsync(host, deviceKey: key);
        var account = new ApiAccount(new MovedWithClients(userId, browser, phone, Guid.Empty, Guid.Empty, Guid.Empty, genesis));
        return new WriteFlows(host, userId, browser, phone, key, account);
    }

    public static WriteBody Request(string key, string type, long startUs, double value, string? unit, long? endUs = null) =>
        new(key, type, startUs, endUs ?? startUs, value, unit);

    /// <summary>
    /// Sends <paramref name="body"/>, signed first when the consumer is a write client of a phone-keyed account. Such a client
    /// only sends a <see cref="WriteBody"/>: any other body would go unsigned and be refused for that alone.
    /// </summary>
    public static async Task<HttpResponseMessage> PostAsync(SyntheticConsumer consumer, object body)
    {
        var sent = consumer.Writer switch
        {
            null => body,
            { } writer when body is WriteBody write => writer.Signed(write),
            _ => throw new InvalidOperationException("A write client of a phone-keyed account signs its writes: send a WriteBody."),
        };
        return await consumer.SendAsync(HttpMethod.Post, "/api/v1/writes", r => r.Content = JsonContent.Create(sent));
    }

    /// <summary>Sends <paramref name="body"/> as it is, unsigned even from a write client of a phone-keyed account.</summary>
    public static Task<HttpResponseMessage> PostUnsignedAsync(SyntheticConsumer consumer, object body) =>
        consumer.SendAsync(HttpMethod.Post, "/api/v1/writes", r => r.Content = JsonContent.Create(body));

    /// <summary>
    /// Asks to delete <paramref name="sample"/> under the default idempotency key, signed when the consumer is a write client
    /// of a phone-keyed account.
    /// </summary>
    public static Task<HttpResponseMessage> DeleteAsync(SyntheticConsumer consumer, Guid sample) =>
        consumer.SendAsync(HttpMethod.Delete, "/api/v1/samples/" + sample, r =>
        {
            if (consumer.Writer is { } writer)
            {
                var (at, signature) = writer.SignedDelete(sample, "delete:" + sample.ToString("N"));
                r.Headers.Add("VitalStream-Signed-At", at.ToString(CultureInfo.InvariantCulture));
                r.Headers.Add("VitalStream-Signature", Convert.ToBase64String(signature));
            }
        });

    public static async Task<JsonElement> JsonAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();

    /// <summary>
    /// A credential made through the web with the given writes (and consent for the restricted ones among them). On a
    /// phone-keyed account it is a write client of those groups with its own signing key, which the phone approves; such a
    /// client neither reads nor writes restricted types.
    /// </summary>
    public async Task<(Guid Id, SyntheticConsumer Consumer)> ConsumerAsync(string[] writes, string[]? consent = null, bool readsOwnWrites = true, string[]? read = null)
    {
        if (account is not null)
        {
            // A write client of a phone-keyed account writes whole groups only: no reads and no restricted types.
            return read is { Length: > 0 } || consent is not null
                ? throw new InvalidOperationException("A phone-keyed account's write client neither reads nor writes restricted types.")
                : await WriterAsync(writes);
        }

        var body = new
        {
            name = "Synthetic consumer",
            readGroups = read ?? [],
            writes,
            readsOwnWrites,
            consentedRestrictedTypes = consent,
            expiresInDays = (int?)null,
            publicKey = read is { Length: > 0 } ? Webhooks.ReceiverKey.PublicText : null,
        };
        var (id, credential) = await CredentialFlows.CreatedAsync(Browser, body);
        return (id, new SyntheticConsumer(Host, credential));
    }

    /// <summary>A credential of a phone-keyed account that reads <paramref name="groups"/>, granted by its phone, and writes nothing.</summary>
    public Task<(Guid Id, SyntheticConsumer Consumer)> ReaderAsync(params string[] groups) =>
        ApiReadFlows.ConsumerAsync(Host, account ?? throw new InvalidOperationException("Only a phone-keyed account's phone grants readers."), groups);

    /// <summary>The web form's body for a write client of <paramref name="writes"/> that signs with <paramref name="signingKey"/>.</summary>
    public static object WriterBody(string[] writes, byte[] signingKey, string[]? consent = null) => new
    {
        name = "Synthetic consumer",
        readGroups = Array.Empty<string>(),
        writes,
        readsOwnWrites = false,
        consentedRestrictedTypes = consent,
        signingKey = Convert.ToBase64String(signingKey),
    };

    public async Task<QueuedWrite> RowAsync(Guid writeId)
    {
        await using var context = Host.Contexts.For(UserId);
        return await context.WriteQueue.AsNoTracking().SingleAsync(w => w.Id == writeId);
    }

    /// <summary>Opens a write's payload with the phone's key, as the app does.</summary>
    public JsonElement Open(QueuedWrite write)
    {
        var padded = DeviceSeal.Open(DeviceKey, new DeviceSealContext(write.UserId, write.DeviceId, write.Id), new HpkeSealed(write.HpkeEnc, write.PayloadCiphertext));
        using var document = JsonDocument.Parse(padded.AsMemory(0, PayloadPadding.UnpaddedLength(padded)));
        return document.RootElement.Clone();
    }

    /// <summary>The phone fetches its writes.</summary>
    public async Task<List<JsonElement>> FetchAsync()
    {
        using var response = await Phone.GetAsync("/sync/v1/writes");
        response.EnsureSuccessStatusCode();
        return [.. (await JsonAsync(response)).GetProperty("writes").EnumerateArray()];
    }

    public Task<HttpResponseMessage> AckAsync(Guid writeId, object body, SyntheticPhone? phone = null) =>
        (phone ?? Phone).SendAsync(HttpMethod.Post, "/sync/v1/writes/" + writeId + "/ack", body: body);

    /// <summary>The phone uploads one sample with these columns, as after writing it to HealthKit.</summary>
    public async Task UploadAsync(Guid uuid, string type, string group, long startUs, long endUs)
    {
        var (batch, dataKey) = await SyntheticBatch.SealAsync(Host, UserId, [uuid], group: group, type: type, span: (startUs, endUs));
        using (dataKey)
        {
            using var response = await Phone.SendAsync(HttpMethod.Post, "/sync/v1/batches", body: batch);
            response.EnsureSuccessStatusCode();
        }
    }

    /// <summary>Queues a body-mass write, has the phone fetch and apply it as <paramref name="sampleUuid"/>, and upload it.</summary>
    public async Task<Guid> WrittenAsync(SyntheticConsumer consumer, Guid sampleUuid, string key = "w")
    {
        var start = NowUs - 60_000_000;
        using var queued = await PostAsync(consumer, Request(key, BodyMass, start, 70, "kg"));
        queued.EnsureSuccessStatusCode();
        var id = (await JsonAsync(queued)).GetProperty("id").GetGuid();
        await FetchAsync();
        (await AckAsync(id, new { outcome = "applied", sampleUuid })).EnsureSuccessStatusCode();
        await UploadAsync(sampleUuid, BodyMass, "body", start, start);
        return id;
    }

    public async ValueTask DisposeAsync()
    {
        Phone.Dispose();
        DeviceKey.Dispose();
        await Task.CompletedTask;
    }

    private async Task<(Guid Id, SyntheticConsumer Consumer)> WriterAsync(string[] groups)
    {
        var signer = SigningKeys.Create();
        var signingKey = SigningKeys.PublicKeyBytes(signer);
        var (id, credential) = await CredentialFlows.CreatedAsync(Browser, WriterBody(groups, signingKey));
        await account!.GrantWriterAsync(Host, id, groups, signingKey);
        return (id, new SyntheticConsumer(Host, credential) { Writer = new WriteSigner(Host, UserId, id, signer) });
    }
}
