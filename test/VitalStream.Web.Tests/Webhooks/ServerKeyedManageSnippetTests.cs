// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using System.Net;
using System.Text.Json;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Ui;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>The agent example of the docs seals group keys that the server accepts and the receiver opens.</summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedManageSnippetTests
{
    private const string Driver = """
        import json, sys
        sys.path.insert(0, sys.argv[1])
        import manage
        print(json.dumps(manage.seal_for(*json.load(sys.stdin))))
        """;

    private static string Python => Environment.GetEnvironmentVariable("VITALSTREAM_TEST_PYTHON") ?? "python3";

    [PostgresFact]
    public async Task WhatThePythonAgentSeals_IsAccepted_AndOnlyTheReceiverOpensIt()
    {
        if (new ToolFactAttribute("python3", "-c", "import cryptography").Skip is not null)
        {
            return;
        }

        await using var stage = await WebhookStage.ServerKeyedAsync();
        var (_, key) = await KeyAsync(stage.Browser, ["activity", "vitals"]);
        using var agent = new SyntheticConsumer(stage.Host, key);
        var keys = (await SendAsync(agent, HttpMethod.Get, ApiPath + "/keys")).Body;
        var receiver = new ReceiverKey();

        var made = await RunAsync(JsonSerializer.Serialize(new object[] { ReceiverKey.Shared.PrivateText, keys, receiver.Text, new[] { "activity" } }));
        var body = new { name = "x", url = WebhookFlows.Url, publicKey = receiver.Text, groups = new[] { "activity" }, credentialId = made.GetProperty("credentialId"), wraps = made.GetProperty("wraps") };
        var (status, created) = await SendAsync(agent, HttpMethod.Post, ApiPath, body);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal([TypeGroup.Activity], (await WebhookFlows.OpenedAsync(stage.Host, stage.UserId, created.GetProperty("id").GetGuid(), receiver)).Select(o => o.Group));
    }

    private static async Task<JsonElement> RunAsync(string input)
    {
        var snippets = Path.Combine(RepositoryPaths.Root(), "docs", "snippets");
        var start = new ProcessStartInfo(Python, ["-B", "-I", "-c", Driver, snippets]) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var process = Process.Start(start)!;
        await process.StandardInput.WriteAsync(input);
        process.StandardInput.Close();
        var errors = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await errors);
        return JsonDocument.Parse(output).RootElement.Clone();
    }
}
