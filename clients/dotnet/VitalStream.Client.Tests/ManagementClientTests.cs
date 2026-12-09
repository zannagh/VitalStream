// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using VitalStream.Client.Crypto;
using VitalStream.Client.Management;
using VitalStream.Client.Records;

namespace VitalStream.Client.Tests;

/// <summary>The management client against a fake server. Keys, groups and secrets here are made up.</summary>
public sealed class ManagementClientTests
{
    private const string Key = "vsm_00000000000000000000000000000001_Zcanaryq8Zcanaryq8Zcanaryq8Zcanaryq8ZcanarA";
    private const string Secret = "vsw_00000000000000000000000000000002_Ycanaryq8Ycanaryq8Ycanaryq8Ycanaryq8YcanarA";

    private readonly ReceiverKey agent = ReceiverKey.Generate();
    private readonly ReceiverKey receiver = ReceiverKey.Generate();
    private readonly Dictionary<string, byte[]> groupKeys = new() { ["activity"] = RandomNumberGenerator.GetBytes(32), ["vitals"] = RandomNumberGenerator.GetBytes(32) };
    private readonly ManagementKeys keys;

    public ManagementClientTests()
    {
        var bare = new ManagementKeys(Guid.NewGuid(), Guid.NewGuid(), 1, []);
        keys = bare with
        {
            Groups = [.. groupKeys.Select(g =>
            {
                var wrap = new AgentWrap(Guid.NewGuid(), g.Key, 1, [], []);
                var (enc, ciphertext) = Hpke.Seal(Convert.FromBase64String(agent.PublicKey), AgentSealing.Info(bare, wrap.WrapId, bare.CredentialId, wrap), g.Value);
                return wrap with { Enc = enc, Ciphertext = ciphertext };
            })],
        };
    }

    [Fact]
    public async Task Create_LocksOnlyTheChosenGroups_ToTheReceiver()
    {
        var id = Guid.NewGuid();
        var server = Server(id);

        var created = await Client(server).CreateAsync(new WebhookSpec("Synthetic hook", "https://hooks.example.test/in", receiver.PublicKey, ["activity"]));

        var body = JsonSerializer.Deserialize<JsonElement>(server.Requests[1].Body!);
        var credential = body.GetProperty("credentialId").GetGuid();
        var wrap = JsonSerializer.Deserialize<AgentWrap>(Assert.Single(body.GetProperty("wraps").EnumerateArray()).GetRawText(), Vectors.Web)!;
        var opened = Hpke.Open(Convert.FromBase64String(receiver.ExportPrivateKey()), wrap.Enc, AgentSealing.Info(keys, wrap.WrapId, credential, wrap), wrap.Ciphertext);
        Assert.Equal(groupKeys["activity"], opened);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("expiresInDays").ValueKind);
        Assert.Equal(id, created.Id);
        Assert.Equal(Secret, created.Secret.Reveal());
        Assert.DoesNotContain("Ycanaryq8", created.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenThePhoneHoldsTheKeys_TheWebhookIsMadeWithoutWraps_AndWaitsForIt()
    {
        var server = Server(Guid.NewGuid(), keys with { Groups = [], AwaitsPhone = true });

        var created = await Client(server).CreateAsync(new WebhookSpec("Synthetic hook", "https://hooks.example.test/in", receiver.PublicKey, ["sleep"]));

        var body = JsonSerializer.Deserialize<JsonElement>(server.Requests[1].Body!);
        Assert.Empty(body.GetProperty("wraps").EnumerateArray());
        Assert.NotEqual(Guid.Empty, body.GetProperty("credentialId").GetGuid());
        Assert.True(created.AwaitsPhone);
    }

    [Fact]
    public async Task AGroupTheKeyDoesNotHold_IsRefused_BeforeAnythingIsSent()
    {
        var server = Server(Guid.NewGuid());

        await Assert.ThrowsAsync<ArgumentException>(
            () => Client(server).CreateAsync(new WebhookSpec("x", "https://hooks.example.test/in", receiver.PublicKey, ["sleep"])));

        Assert.Single(server.Requests);
    }

    [Theory]
    [InlineData("pause", "POST", "/pause")]
    [InlineData("resume", "POST", "/resume")]
    [InlineData("ping", "POST", "/ping")]
    [InlineData("delete", "DELETE", "")]
    public async Task Actions_GoToTheirPaths(string action, string method, string suffix)
    {
        var id = Guid.NewGuid();
        var server = new FakeServer((_, _) => (HttpStatusCode.NoContent, string.Empty));
        var client = Client(server);

        await (action switch
        {
            "pause" => client.PauseAsync(id),
            "resume" => client.ResumeAsync(id),
            "ping" => client.PingAsync(id),
            _ => client.DeleteAsync(id),
        });

        Assert.Equal((method, $"/api/v1/webhooks/{id}{suffix}"), (server.Requests[0].Method.Method, server.Requests[0].PathAndQuery));
        Assert.Equal("Bearer " + Key, server.Requests[0].Authorization);
    }

    private FakeServer Server(Guid id, ManagementKeys? held = null) => new((request, _) => request.Method == HttpMethod.Get
        ? (HttpStatusCode.OK, JsonSerializer.Serialize(held ?? keys, Vectors.Web))
        : (HttpStatusCode.OK, $$"""{"id":"{{id}}","secret":"{{Secret}}","expiresAt":null,"awaitsPhone":{{((held ?? keys).AwaitsPhone ? "true" : "false")}}}"""));

    private WebhookManagementClient Client(FakeServer server) =>
        new(server.Client(), new Uri(FakeServer.Origin), ManagementKey.Parse(Key), agent);
}
