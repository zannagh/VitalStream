// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Push;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Push;

/// <summary>The request the real sender makes, the provider token it signs, and how it reads Apple's answers.</summary>
public sealed class ApnsSenderTests
{
    private const string DeviceToken = "00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff";

    [Theory]
    [InlineData(false, ApnsSender.ProductionHost)]
    [InlineData(true, ApnsSender.SandboxHost)]
    public async Task Hint_IsASilentBackgroundPushWithAFixedBody_AndASignedProviderToken(bool sandbox, string host)
    {
        var handler = new CapturingHandler(HttpStatusCode.OK, string.Empty);
        var clock = new TestClock();

        var result = await Sender(handler, clock, sandbox).SendAsync(DeviceToken, CancellationToken.None);

        Assert.Equal(PushResult.Sent, result);
        var request = handler.Request!;
        Assert.Equal(new Uri(host + "/3/device/" + DeviceToken), request.RequestUri);
        Assert.Equal(HttpVersion.Version20, request.Version);
        Assert.Equal("background", Header(request, "apns-push-type"));
        Assert.Equal("5", Header(request, "apns-priority"));
        Assert.Equal(PushSecrets.Topic, Header(request, "apns-topic"));
        Assert.Equal("""{"aps":{"content-available":1},"w":1}""", handler.Body);
        Assert.Equal("bearer", request.Headers.Authorization!.Scheme);
        var parts = request.Headers.Authorization.Parameter!.Split('.');
        using var header = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[0]));
        using var payload = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
        Assert.Equal("ES256", header.RootElement.GetProperty("alg").GetString());
        Assert.Equal(PushSecrets.KeyId, header.RootElement.GetProperty("kid").GetString());
        Assert.Equal(PushSecrets.TeamId, payload.RootElement.GetProperty("iss").GetString());
        Assert.Equal(clock.Now.ToUnixTimeSeconds(), payload.RootElement.GetProperty("iat").GetInt64());
        Assert.True(PushSecrets.Key.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), Base64Url.DecodeFromChars(parts[2]), HashAlgorithmName.SHA256));
    }

    [Theory]
    [InlineData(HttpStatusCode.Gone, "{\"reason\":\"Unregistered\"}", PushResult.TokenGone)]
    [InlineData(HttpStatusCode.BadRequest, "{\"reason\":\"BadDeviceToken\"}", PushResult.TokenGone)]
    [InlineData(HttpStatusCode.BadRequest, "{\"reason\":\"BadTopic\"}", PushResult.Failed)]
    [InlineData(HttpStatusCode.TooManyRequests, "{\"reason\":\"TooManyRequests\"}", PushResult.Failed)]
    [InlineData(HttpStatusCode.InternalServerError, "", PushResult.Failed)]
    public async Task AppleAnswers_AreReadAsSentGoneOrFailed(HttpStatusCode status, string body, PushResult expected) =>
        Assert.Equal(expected, await Sender(new CapturingHandler(status, body), new TestClock()).SendAsync(DeviceToken, CancellationToken.None));

    [Fact]
    public void ProviderToken_IsReusedFor40Minutes_ThenRenewed()
    {
        var clock = new TestClock();
        var token = new ApnsToken(Options.Create(PushSecrets.Secrets()), clock);

        var first = token.Get();
        clock.Now += ApnsToken.Lifetime - TimeSpan.FromSeconds(1);
        var reused = token.Get();
        clock.Now += TimeSpan.FromSeconds(1);
        var renewed = token.Get();

        Assert.Equal(first, reused);
        Assert.NotEqual(first, renewed);
    }

    [Fact]
    public void Validation_NamesBadSecretsWithoutTheirValues_AndIgnoresThemWhileDisabled()
    {
        using var rsa = RSA.Create(2048);
        var bad = new ApnsSecrets { PrivateKey = rsa.ExportPkcs8PrivateKeyPem(), KeyId = "short", TeamId = null, Topic = "has space" };

        var result = new ApnsSecretsValidation(Options.Create(new ApnsOptions { Enabled = true })).Validate(null, bad);
        var good = new ApnsSecretsValidation(Options.Create(new ApnsOptions { Enabled = true })).Validate(null, PushSecrets.Secrets());
        var off = new ApnsSecretsValidation(Options.Create(new ApnsOptions())).Validate(null, new ApnsSecrets());

        Assert.True(result.Failed);
        foreach (var name in new[] { ApnsSecrets.PrivateKeyName, ApnsSecrets.KeyIdName, ApnsSecrets.TeamIdName, ApnsSecrets.TopicName })
        {
            Assert.Contains(name, result.FailureMessage, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("short", result.FailureMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE KEY", result.FailureMessage, StringComparison.Ordinal);
        Assert.True(good.Succeeded);
        Assert.True(off.Succeeded);
    }

    private static ApnsSender Sender(CapturingHandler handler, TestClock clock, bool sandbox = false) => new(
        new SingleClientFactory(handler),
        new ApnsToken(Options.Create(PushSecrets.Secrets()), clock),
        Options.Create(new ApnsOptions { Enabled = true, UseSandbox = sandbox }),
        Options.Create(PushSecrets.Secrets()));

    private static string Header(HttpRequestMessage request, string name) => string.Join(",", request.Headers.GetValues(name));

    private sealed class CapturingHandler(HttpStatusCode status, string answer) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(answer) };
        }
    }

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
