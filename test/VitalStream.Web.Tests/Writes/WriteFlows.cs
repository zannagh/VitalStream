// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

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

    private WriteFlows(IdentityHost host, Guid userId, Browser browser, SyntheticPhone phone, Key deviceKey)
    {
        (Host, UserId, Browser, Phone, DeviceKey) = (host, userId, browser, phone, deviceKey);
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
        var phone = pairPhone ? await SyntheticPhone.PairAsync(host, browser, key) : SyntheticPhone.Unenrolled(host);
        return new WriteFlows(host, userId, browser, phone, key);
    }

    public static object Request(string key, string type, long startUs, double value, string? unit, long? endUs = null) =>
        new { idempotencyKey = key, type, startUs, endUs = endUs ?? startUs, value, unit };

    public static async Task<HttpResponseMessage> PostAsync(SyntheticConsumer consumer, object body) =>
        await consumer.SendAsync(HttpMethod.Post, "/api/v1/writes", r => r.Content = JsonContent.Create(body));

    public static async Task<JsonElement> JsonAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();

    /// <summary>A credential made through the web with the given writes (and consent for the restricted ones among them).</summary>
    public async Task<(Guid Id, SyntheticConsumer Consumer)> ConsumerAsync(string[] writes, string[]? consent = null, bool readsOwnWrites = true, string[]? read = null)
    {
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
}
