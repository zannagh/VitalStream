// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Client.Records;

namespace VitalStream.Client.Tests;

/// <summary>Addresses, redirects, network failures and limits of the transport. Every value here is made up.</summary>
public sealed class TransportTests
{
    private static readonly ApiCredential Credential = ApiCredential.Parse($"vs_{new string('1', 32)}_{new string('A', 43)}");
    private static readonly ReceiverKey Key = ReceiverKey.Generate();

    [Theory]
    [InlineData("http://vitalstream.test")]
    [InlineData("https://vitalstream.test/?x=1")]
    [InlineData("https://vitalstream.test/#top")]
    [InlineData("https://vitalstream.test?")]
    [InlineData("https://user:pw@vitalstream.test")]
    [InlineData("ftp://vitalstream.test")]
    public void AServerAddress_WithoutHttpsOrWithExtras_IsRefused(string address)
    {
        using var http = new HttpClient();

        Assert.Throws<ArgumentException>(() => new VitalStreamClient(http, new Uri(address), Credential, Key));
    }

    [Theory]
    [InlineData("https://vitalstream.test", "https://vitalstream.test/api/v1/me")]
    [InlineData("https://vitalstream.test/base/", "https://vitalstream.test/base/api/v1/me")]
    [InlineData("http://localhost:5000", "http://localhost:5000/api/v1/me")]
    [InlineData("http://127.0.0.1:8080", "http://127.0.0.1:8080/api/v1/me")]
    public async Task AServerAddress_OverHttpsOrLocal_IsAccepted(string address, string expected)
    {
        var server = new FakeServer((_, _) => (HttpStatusCode.OK, """{"credentialId":"00000000-0000-0000-0000-000000000001","name":"x","scopes":[],"readableGroups":[],"expiresAt":"2026-01-01T00:00:00Z"}"""));

        await new VitalStreamClient(server.Client(), new Uri(address), Credential, Key).GetMeAsync();

        Assert.Equal(new Uri(expected).PathAndQuery, server.Requests[0].PathAndQuery);
    }

    [Fact]
    public async Task AnAnswerFromAnotherAddress_IsRefused()
    {
        var server = new FakeServer((request, _) =>
        {
            request.RequestUri = new Uri("https://elsewhere.example.test/api/v1/me");
            return (HttpStatusCode.OK, "{}");
        });

        var thrown = await Assert.ThrowsAsync<VitalStreamApiException>(() => Client(server).GetMeAsync());

        Assert.Equal(default, thrown.StatusCode);
        Assert.Contains("redirect", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANetworkFailure_IsAnApiException_WithTheErrorInside()
    {
        var server = new FakeServer((_, _) => throw new HttpRequestException("connection refused"));

        var thrown = await Assert.ThrowsAsync<VitalStreamApiException>(() => Client(server).GetTypesAsync());

        Assert.Equal(default, thrown.StatusCode);
        Assert.IsType<HttpRequestException>(thrown.InnerException);
    }

    [Fact]
    public async Task ACancellation_StaysACancellation()
    {
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(new FakeServer((_, _) => (HttpStatusCode.OK, "{}"))).GetTypesAsync(cancel.Token));
    }

    [Fact]
    public void RetryDelays_AboveAnHour_AreRefused()
    {
        var options = new VitalStreamClientOptions { MaxRetryDelay = VitalStreamClientOptions.DelayLimit };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxRetryDelay = TimeSpan.FromHours(1) + TimeSpan.FromTicks(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => options.FirstRetryDelay = TimeSpan.FromDays(1));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task AnEmptySampleType_IsRefused_BeforeAnythingIsSent(string type)
    {
        var server = new FakeServer((_, _) => (HttpStatusCode.OK, "{}"));

        await Assert.ThrowsAsync<ArgumentException>(() => Client(server).GetSamplePageAsync(type));

        Assert.Empty(server.Requests);
    }

    private static VitalStreamClient Client(FakeServer server) => new(server.Client(), new Uri(FakeServer.Origin), Credential, Key);
}
