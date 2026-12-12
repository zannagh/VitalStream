// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Export;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.DataKeys;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Payload;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// The export holds the account's data exactly as stored, and the recovery code alone opens it offline: no pepper, no
/// server, no passphrase. Nothing secret of the server or of API credentials is in it.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ExportTests
{
    [PostgresFact]
    public async Task Export_NeedsTheStepUp_AndOpensOfflineWithTheRecoveryCodeAlone()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, recoveryCode) = await AccountSetupFlows.SetUpAccountAsync(host);
        using var stale = await IdentityFlows.SignedInAsync(host, userId, SignInMethod.Apple);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);
        using var phone = await SyntheticPhone.PairAsync(host, browser);
        var uuid = Guid.NewGuid();
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [uuid], payload: _ => "synthetic-export-value");
        dataKey.Dispose();
        await UploadTests.UploadAsync(phone, batch);
        await CredentialFlows.CreatedAsync(browser);

        Assert.Equal(HttpStatusCode.Forbidden, (await stale.PostAsync("/account/export")).StatusCode);
        using var answer = await browser.PostAsync("/account/export");
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("application/zip", answer.Content.Headers.ContentType?.MediaType);
        Assert.Contains("no-store", answer.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);

        using var zip = new ZipArchive(new MemoryStream(await answer.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
        var account = Json(zip, "account.json");
        Assert.Equal(userId, account.GetProperty("userId").GetGuid());
        Assert.Equal("vitalstream-export-1", account.GetProperty("format").GetString());
        Assert.Single(account.GetProperty("devices").EnumerateArray());
        var credential = Assert.Single(account.GetProperty("credentials").EnumerateArray());
        Assert.False(credential.TryGetProperty("verifier", out _));
        var text = string.Join('\n', zip.Entries.Select(e => Read(e)));
        Assert.DoesNotContain("synthetic-export-value", text, StringComparison.Ordinal);
        Assert.DoesNotContain(passphrase, text, StringComparison.Ordinal);

        var sample = Lines(zip, "samples-0001.ndjson").Single();
        Assert.Equal(uuid, sample.GetProperty("uuid").GetGuid());
        Assert.Equal("synthetic-export-value", OpenOffline(account, Lines(zip, "data-keys.ndjson"), sample, recoveryCode));
    }

    [PostgresFact]
    public async Task AccountWithoutData_ExportsItsAccountFileOnly()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, _) = await AccountSetupFlows.SetUpAccountAsync(host);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);

        using var answer = await browser.PostAsync("/account/export");

        using var zip = new ZipArchive(new MemoryStream(await answer.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
        Assert.Equal(["README.txt", "account.json", "data-keys.ndjson"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        Assert.Empty(Lines(zip, "data-keys.ndjson"));
    }

    [Fact]
    public void OneExportPerAccountAtATime_AndADailyLimit()
    {
        var clock = new TestClock();
        var slots = new ExportSlots(Options.Create(new ExportOptions { DailyExports = 2 }), clock);
        var userId = Guid.NewGuid();
        Assert.Equal(ExportStart.Granted, slots.TryBegin(userId));
        Assert.Equal(ExportStart.Busy, slots.TryBegin(userId));
        Assert.Equal(ExportStart.Granted, slots.TryBegin(Guid.NewGuid()));
        slots.End(userId);
        Assert.Equal(ExportStart.Granted, slots.TryBegin(userId));
        slots.End(userId);
        Assert.Equal(ExportStart.DailyLimit, slots.TryBegin(userId));
        clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(ExportStart.Granted, slots.TryBegin(userId));
    }

    [PostgresFact]
    public async Task Deadline_EndsTheExport_AndReleasesTheSnapshotAndTheSlot()
    {
        await using var host = IdentityHost.Start(
            services => services.ConfigureDbContext<VitalStreamDbContext>(options => options.AddInterceptors(new HeldSnapshots())),
            ("VitalStream:Export:Deadline", "00:00:00"),
            ("VitalStream:Export:DailyExports", "3"));
        var (userId, browser, passphrase, _) = await AccountSetupFlows.SetUpAccountAsync(host);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);

        // A deadline already passed ends each export before its first byte; each still counts against the day.
        for (var i = 0; i < 3; i++)
        {
            using var answer = await browser.PostAsync("/account/export");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
        }

        using var limited = await browser.PostAsync("/account/export");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        await using var admin = host.Database.CreateContextWithoutRetries(null);
        var open = await admin.Database.SqlQueryRaw<long>("SELECT count(*) AS \"Value\" FROM pg_stat_activity WHERE state LIKE 'idle in transaction%' AND datname = current_database()").SingleAsync();
        Assert.Equal(0, open);
    }

    // Only what the export holds and the recovery code: the same steps the export's README.txt lists.
    private static string OpenOffline(JsonElement account, IEnumerable<JsonElement> dataKeys, JsonElement sample, string recoveryCode)
    {
        var userId = account.GetProperty("userId").GetGuid();
        var keyEpoch = account.GetProperty("keyEpoch").GetInt32();
        var wrap = account.GetProperty("recoveryWrap");
        using var rootKey = RootKeyWraps.UnwrapWithRecoveryCode(
            new WrapHeader(userId, wrap.GetProperty("id").GetGuid(), wrap.GetProperty("keyEpoch").GetInt32()),
            RecoveryCode.Parse(recoveryCode),
            new WrappedKey(Bytes(wrap, "salt"), Bytes(wrap, "nonce")!, Bytes(wrap, "ciphertext")!));

        var key = dataKeys.Single(k => k.GetProperty("id").GetGuid() == sample.GetProperty("dataKeyId").GetGuid());
        var group = key.GetProperty("group").GetString()!;
        var groupEpoch = key.GetProperty("groupEpoch").GetInt32();
        var groupRow = account.GetProperty("groupKeys").EnumerateArray()
            .Single(g => g.GetProperty("group").GetString() == group && g.GetProperty("groupEpoch").GetInt32() == groupEpoch);
        using var groupKey = rootKey.OpenPrivateKey(RootSealSlot.Group(userId, keyEpoch, group, groupEpoch), Bytes(groupRow, "wrappedPrivateKey")!);
        using var dataKey = DataKeySealer.Open(
            groupKey,
            new DataKeyContext(userId, group, groupEpoch),
            new SealedDataKey(Bytes(key, "hpkeEnc")!, Bytes(key, "wrappedDek")!, Bytes(key, "commitTag")!));
        var aad = new SampleAad(
            userId,
            sample.GetProperty("uuid").GetGuid(),
            sample.GetProperty("type").GetString()!,
            sample.GetProperty("startUs").GetInt64(),
            sample.GetProperty("endUs").GetInt64(),
            sample.GetProperty("sourceId").GetGuid(),
            sample.GetProperty("payloadVersion").GetInt32());
        return Encoding.UTF8.GetString(SamplePayloadCipher.Open(dataKey, aad, [.. Bytes(sample, "nonce")!, .. Bytes(sample, "ciphertext")!]));
    }

    private static byte[]? Bytes(JsonElement element, string name) =>
        element.GetProperty(name).ValueKind == JsonValueKind.Null ? null : element.GetProperty(name).GetBytesFromBase64();

    private static JsonElement Json(ZipArchive zip, string name) => JsonDocument.Parse(Read(zip.GetEntry(name)!)).RootElement.Clone();

    private static List<JsonElement> Lines(ZipArchive zip, string name) =>
        [.. Read(zip.GetEntry(name)!).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement.Clone())];

    private static string Read(ZipArchiveEntry entry)
    {
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
