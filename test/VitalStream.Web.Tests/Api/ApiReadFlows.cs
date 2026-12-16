// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Api;

/// <summary>
/// Accounts made by phone setup whose phone uploaded synthetic samples (made-up markers, nothing health-like), and API
/// reads with a credential the phone granted. Sample <c>i</c> of a batch starts at <c>i</c> seconds and ends 500 µs later.
/// </summary>
internal static class ApiReadFlows
{
    public const string StepType = SyntheticBatch.StepType;

    public const string HeartType = "HKQuantityTypeIdentifierHeartRate";

    public static async Task<ApiAccount> AccountAsync(IdentityHost host)
    {
        var (userId, browser, phone, genesis) = await PhoneSetupFlows.ReadyAsync(host);
        return new ApiAccount(new MovedWithClients(userId, browser, phone, Guid.Empty, Guid.Empty, Guid.Empty, genesis));
    }

    /// <summary>Uploads <paramref name="count"/> new samples of one type and returns their ids.</summary>
    public static async Task<Guid[]> UploadAsync(
        IdentityHost host,
        Guid userId,
        SyntheticPhone phone,
        int count,
        string group = "activity",
        string type = StepType,
        string marker = "synthetic")
    {
        var uuids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToArray();
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, uuids, marker, group, type);
        using var owned = dataKey;
        await UploadTests.UploadAsync(phone, batch);
        return uuids;
    }

    /// <summary>A consumer with a new credential of the account that reads <paramref name="groups"/>, granted by its phone.</summary>
    public static async Task<(Guid Id, SyntheticConsumer Consumer)> ConsumerAsync(IdentityHost host, ApiAccount account, params string[] groups)
    {
        var (id, credential) = await CredentialFlows.CreatedAsync(account.Browser, CredentialFlows.Body(read: groups));
        await account.GrantAsync(host, id, groups);
        return (id, new SyntheticConsumer(host, credential));
    }

    public static async Task<(HttpStatusCode Status, JsonElement Body)> GetAsync(SyntheticConsumer consumer, string path)
    {
        using var response = await consumer.SendAsync(HttpMethod.Get, path);
        var text = await response.Content.ReadAsStringAsync();
        if (text.Length == 0)
        {
            return (response.StatusCode, default);
        }

        using var document = JsonDocument.Parse(text);
        return (response.StatusCode, document.RootElement.Clone());
    }

    public static async Task<JsonElement> OkAsync(SyntheticConsumer consumer, string path)
    {
        var (status, body) = await GetAsync(consumer, path);
        Assert.Equal(HttpStatusCode.OK, status);
        return body;
    }

    public static async Task<HttpStatusCode> StatusAsync(SyntheticConsumer consumer, string path) =>
        (await GetAsync(consumer, path)).Status;

    public static string SamplesPath(string type = StepType, int? limit = null, string? cursor = null, long? fromUs = null, long? toUs = null)
    {
        var query = new List<string> { "type=" + Uri.EscapeDataString(type) };
        AddIf(query, "limit", limit);
        AddIf(query, "fromUs", fromUs);
        AddIf(query, "toUs", toUs);
        if (cursor is not null)
        {
            query.Add("cursor=" + Uri.EscapeDataString(cursor));
        }

        return "/api/v1/samples?" + string.Join('&', query);
    }

    public static string ChangesPath(int? limit = null, string? cursor = null)
    {
        var query = new List<string>();
        AddIf(query, "limit", limit);
        if (cursor is not null)
        {
            query.Add("cursor=" + Uri.EscapeDataString(cursor));
        }

        return "/api/v1/changes" + (query.Count > 0 ? "?" + string.Join('&', query) : string.Empty);
    }

    public static Guid[] Uuids(JsonElement items) => [.. items.EnumerateArray().Select(i => i.GetProperty("uuid").GetGuid())];

    /// <summary>Every sample of the feed and type, page by page.</summary>
    public static async Task<List<JsonElement>> AllSamplesAsync(SyntheticConsumer consumer, int limit, string type = StepType)
    {
        var all = new List<JsonElement>();
        string? cursor = null;
        do
        {
            var page = await OkAsync(consumer, SamplesPath(type, limit, cursor));
            all.AddRange(page.GetProperty("records").EnumerateArray());
            cursor = page.GetProperty("nextCursor").GetString();
        }
        while (cursor is not null);
        return all;
    }

    private static void AddIf<T>(List<string> query, string name, T? value)
        where T : struct
    {
        if (value is { } v)
        {
            query.Add(name + "=" + v);
        }
    }
}
