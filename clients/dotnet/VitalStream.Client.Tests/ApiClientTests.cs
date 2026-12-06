// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text;
using System.Text.Json;
using VitalStream.Client.Api;
using VitalStream.Client.Records;

namespace VitalStream.Client.Tests;

/// <summary>The read client against a fake server that replays the api-pages vector. Every credential here is made up.</summary>
public sealed class ApiClientTests
{
    private const string SecretPart = "Zcanaryq8Zcanaryq8Zcanaryq8Zcanaryq8ZcanarA";

    private static readonly JsonElement Vector = Vectors.Load("vs1/api-pages.json");
    private static readonly string[] Pages = [.. Vector.GetProperty("pages").EnumerateArray().Select(p => p.GetString()!)];
    private static readonly Guid CredentialId = ApiPagesVectorTests.Pages()[0].Keys.CredentialId;
    private static readonly string Token = $"vs_{CredentialId:N}_{SecretPart}";

    [Fact]
    public async Task Samples_FollowTheCursor_AndOpenEveryPage()
    {
        var cursor = ApiPagesVectorTests.Pages()[0].NextCursor!;
        var server = new FakeServer((request, _) =>
            (HttpStatusCode.OK, request.RequestUri!.Query.Contains("cursor=", StringComparison.Ordinal) ? Pages[1] : Pages[0]));

        var opened = new List<string>();
        await foreach (var record in Client(server).SamplesAsync(Vector.Text("type")))
        {
            opened.Add(Encoding.UTF8.GetString(record.Payload!));
        }

        Assert.Equal(Vector.GetProperty("payloads").EnumerateArray().Select(p => p.GetString()), opened);
        Assert.All(server.Requests, r => Assert.Equal("Bearer " + Token, r.Authorization));
        Assert.Equal("/api/v1/samples?type=HKQuantityTypeIdentifierStepCount&limit=500", server.Requests[0].PathAndQuery);
        Assert.EndsWith("&cursor=" + Uri.EscapeDataString(cursor), server.Requests[1].PathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A429_IsRetried_UntilItPasses()
    {
        var calls = 0;
        var server = new FakeServer((_, _) => ++calls < 3 ? (HttpStatusCode.TooManyRequests, "{}") : (HttpStatusCode.OK, Pages[0]));

        var page = await Client(server).GetSamplePageAsync("HKQuantityTypeIdentifierStepCount");

        Assert.Equal(3, calls);
        Assert.Equal(2, page.Records.Count);
    }

    [Fact]
    public async Task A429_IsThrown_AfterTheRetries()
    {
        var server = new FakeServer((_, _) => (HttpStatusCode.TooManyRequests, "{}"));

        var thrown = await Assert.ThrowsAsync<VitalStreamApiException>(() => Client(server).GetTypesAsync());

        Assert.Equal(HttpStatusCode.TooManyRequests, thrown.StatusCode);
        Assert.Equal(new VitalStreamClientOptions().MaxRetries + 1, server.Requests.Count);
    }

    [Fact]
    public async Task A401_IsNotRetried_AndNamesNoSecret()
    {
        var server = new FakeServer((_, _) => (HttpStatusCode.Unauthorized, "{}"));

        var thrown = await Assert.ThrowsAsync<VitalStreamApiException>(() => Client(server).GetMeAsync());

        Assert.Single(server.Requests);
        Assert.Equal("VitalStream answered 401 to GET /api/v1/me.", thrown.Message);
        Assert.DoesNotContain(SecretPart, thrown.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(SecretPart, ApiCredential.Parse(Token).ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnExpiredChangeCursor_IsItsOwnException_WithoutTheCursor()
    {
        var server = new FakeServer((_, _) => (HttpStatusCode.Gone, "{}"));

        var thrown = await Assert.ThrowsAsync<ChangeCursorExpiredException>(() => Client(server).GetChangesAsync("old-cursor-Zcanaryq8"));

        Assert.DoesNotContain("Zcanaryq8", thrown.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheChangeFeed_CarriesTheCursor_UntilNothingIsLeft()
    {
        var server = new FakeServer((request, _) =>
            (HttpStatusCode.OK, request.RequestUri!.Query.Contains("cursor=c1", StringComparison.Ordinal) ? Changes("c2", false) : Changes("c1", true)));

        var pages = new List<ChangePage>();
        await foreach (var changes in Client(server).ChangesAsync())
        {
            pages.Add(changes);
        }

        Assert.Equal(["c1", "c2"], pages.Select(p => p.NextCursor));
        Assert.All(pages, p => Assert.Equal(RecordStatus.Opened, Assert.Single(p.Records).Status));
        Assert.Equal("/api/v1/changes?limit=500&cursor=c1", server.Requests[1].PathAndQuery);
    }

    [Fact]
    public async Task AMissingSample_IsNull_OnlyForTheApisOwnNotFound()
    {
        var bare = new FakeServer((_, _) => (HttpStatusCode.NotFound, string.Empty));
        var other = new FakeServer((_, _) => (HttpStatusCode.NotFound, "<html>not here</html>"));

        Assert.Null(await Client(bare).GetSampleAsync(Guid.NewGuid()));
        var thrown = await Assert.ThrowsAsync<VitalStreamApiException>(() => Client(other).GetSampleAsync(Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.NotFound, thrown.StatusCode);
    }

    [Fact]
    public async Task SamplePaging_Throws_WhenTheCursorDoesNotAdvance()
    {
        var server = new FakeServer((_, _) => (HttpStatusCode.OK, Pages[0]));

        await Assert.ThrowsAsync<VitalStreamApiException>(async () =>
        {
            await foreach (var record in Client(server).SamplesAsync(Vector.Text("type")))
            {
                Assert.NotNull(record);
            }
        });
        Assert.Equal(2, server.Requests.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("c0")]
    public async Task TheChangeFeed_Throws_WhenMoreIsPromisedWithoutANewCursor(string? next)
    {
        var server = new FakeServer((request, _) =>
            (HttpStatusCode.OK, request.RequestUri!.Query.Contains("cursor=", StringComparison.Ordinal) ? Changes(next, true) : Changes("c0", true)));

        await Assert.ThrowsAsync<VitalStreamApiException>(async () =>
        {
            await foreach (var page in Client(server).ChangesAsync())
            {
                Assert.NotNull(page);
            }
        });
        Assert.Equal(2, server.Requests.Count);
    }

    [Theory]
    [InlineData("86400", 60)]
    [InlineData("3", 3)]
    [InlineData("-5", 2)]
    [InlineData(null, 2)]
    public async Task RetryAfter_IsHonoured_UpToTheLongestWait(string? retryAfter, int seconds)
    {
        var calls = 0;
        var server = new FakeServer((_, _) => ++calls < 2 ? (HttpStatusCode.TooManyRequests, "{}") : (HttpStatusCode.OK, Pages[0])) { RetryAfter = retryAfter };
        var delays = new List<TimeSpan>();

        await Client(server, delays).GetSamplePageAsync("HKQuantityTypeIdentifierStepCount");

        Assert.Equal([TimeSpan.FromSeconds(seconds)], delays);
    }

    [Fact]
    public async Task WithoutRetryAfter_TheWaitDoubles_AndStopsAtTheCap()
    {
        var server = new FakeServer((_, _) => (HttpStatusCode.TooManyRequests, "{}"));
        var delays = new List<TimeSpan>();
        var options = new VitalStreamClientOptions { MaxRetries = VitalStreamClientOptions.RetryLimit, FirstRetryDelay = TimeSpan.FromSeconds(10) };

        await Assert.ThrowsAsync<VitalStreamApiException>(() => Client(server, delays, options).GetTypesAsync());

        Assert.Equal([10, 20, 40, 60, 60, 60, 60, 60, 60, 60], delays.Select(d => (int)d.TotalSeconds));
        Assert.Equal(VitalStreamClientOptions.RetryLimit + 1, server.Requests.Count);
    }

    [Fact]
    public void Options_RefuseValuesThatCouldOverflowTheBackoff()
    {
        var options = new VitalStreamClientOptions { FirstRetryDelay = VitalStreamClientOptions.DelayLimit, MaxRetryDelay = VitalStreamClientOptions.DelayLimit };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxRetries = VitalStreamClientOptions.RetryLimit + 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxRetries = -1);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.FirstRetryDelay = TimeSpan.Zero);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxRetryDelay = TimeSpan.FromSeconds(-1));
        Assert.Equal(options.MaxRetryDelay, options.DelayFor(VitalStreamClientOptions.RetryLimit, null));
        Assert.Equal(TimeSpan.Zero, options.DelayFor(0, TimeSpan.FromSeconds(-5)));
    }

    [Fact]
    public async Task AWrite_SendsTheRequest_AndReadsTheAnswer()
    {
        var id = Guid.NewGuid();
        var server = new FakeServer((_, _) => (HttpStatusCode.Accepted,
            $$"""{"id":"{{id}}","operation":"insert","type":"HKQuantityTypeIdentifierStepCount","tier":"low","status":"Pending","createdAt":"2026-01-01T00:00:00Z","expiresAt":"2026-01-02T00:00:00Z","appliedAt":null,"verified":false,"sampleUuid":null}"""));

        var write = await Client(server).WriteAsync(new WriteRequest("synthetic-1", "HKQuantityTypeIdentifierStepCount", 0, 1_000_000, 12, "count"));

        var category = await Client(server).WriteAsync(new WriteRequest("synthetic-2", "HKCategoryTypeIdentifierMindfulSession", 0, 1, 0));

        Assert.Equal((id, "Pending"), (write.Id, write.Status));
        Assert.Contains("\"unit\":null", server.Requests[1].Body, StringComparison.Ordinal);
        Assert.NotNull(category);
        Assert.Equal(
            """{"idempotencyKey":"synthetic-1","type":"HKQuantityTypeIdentifierStepCount","startUs":0,"endUs":1000000,"value":12,"unit":"count"}""",
            server.Requests[0].Body);
    }

    private static string Changes(string? next, bool more)
    {
        var page = JsonSerializer.Deserialize<JsonElement>(Pages[1]);
        var cursor = next is null ? "null" : $"\"{next}\"";
        return $$"""{"keys":{{page.GetProperty("keys").GetRawText()}},"records":{{page.GetProperty("records").GetRawText()}},"nextCursor":{{cursor}},"hasMore":{{(more ? "true" : "false")}}}""";
    }

    private static VitalStreamClient Client(FakeServer server, List<TimeSpan>? delays = null, VitalStreamClientOptions? options = null)
    {
        options ??= new VitalStreamClientOptions();
        options.Sleep = (delay, _) =>
        {
            delays?.Add(delay);
            return Task.CompletedTask;
        };
        return new(server.Client(), new Uri(FakeServer.Origin), ApiCredential.Parse(Token), ReceiverKey.Parse(Vector.Text("privateKey")), options: options);
    }
}
