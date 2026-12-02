// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VitalStream.Web.Tests.Ui;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>The receiver examples of the docs, run as they stand against the recorded delivery.</summary>
public sealed class WebhookSnippetTests
{
    private const string PythonDriver = """
        import json, sys
        sys.path.insert(0, sys.argv[1])
        import receiver as r
        v = json.load(sys.stdin)
        h = {"X-VitalStream-Delivery": v["deliveryId"], "X-VitalStream-Timestamp": v["timestamp"], "X-VitalStream-Signature": v["signature"]}
        body, now = v["body"].encode(), int(v["timestamp"])
        r.verify(v["secret"], h, body, now)
        for args in ((h, body + b" ", now), (h, body, now + 301), ({**h, "X-VitalStream-Timestamp": str(now + 1)}, body, now)):
            try:
                r.verify(v["secret"], *args)
            except ValueError:
                continue
            sys.exit("accepted a wrong message")
        print(json.dumps([p.decode() for _, p in r.open_records(v["secret"], json.loads(body)) if p is not None]))
        """;

    private const string NodeDriver = """
        const { verify, openRecords } = await import(process.env.RECEIVER);
        let text = ""; for await (const part of process.stdin) text += part;
        const v = JSON.parse(text);
        const h = { "x-vitalstream-delivery": v.deliveryId, "x-vitalstream-timestamp": v.timestamp, "x-vitalstream-signature": v.signature };
        const body = Buffer.from(v.body), now = Number(v.timestamp);
        verify(v.secret, h, body, now);
        for (const args of [[h, Buffer.from(v.body + " "), now], [h, body, now + 301], [{ ...h, "x-vitalstream-timestamp": String(now + 1) }, body, now]]) {
          let refused = false; try { verify(v.secret, ...args); } catch { refused = true; }
          if (!refused) throw new Error("accepted a wrong message");
        }
        console.log(JSON.stringify(openRecords(v.secret, JSON.parse(v.body)).filter((r) => r.payload).map((r) => r.payload.toString())));
        """;

    private static string Snippets => Path.Combine(RepositoryPaths.Root(), "docs", "snippets");

    private static string Python => Environment.GetEnvironmentVariable("VITALSTREAM_TEST_PYTHON") ?? "python3";

    [Fact]
    public void CSharp_ChecksAndOpensTheDelivery()
    {
        var v = WebhookVector.Load();
        var receiver = new WebhookReceiver(v.Secret);
        var (body, now) = (Encoding.UTF8.GetBytes(v.Body), DateTimeOffset.FromUnixTimeSeconds(long.Parse(v.Timestamp)));

        receiver.Verify(v.DeliveryId, v.Timestamp, v.Signature, body, now);
        Assert.Throws<CryptographicException>(() => receiver.Verify(v.DeliveryId, v.Timestamp, v.Signature, [.. body, 32], now));
        Assert.Throws<CryptographicException>(() => receiver.Verify(v.DeliveryId, v.Timestamp, v.Signature, body, now.AddSeconds(301)));
        var opened = receiver.Open(JsonDocument.Parse(body).RootElement);
        Assert.Equal(v.Payloads, opened.Where(r => r.Payload is not null).Select(r => Encoding.UTF8.GetString(r.Payload!)));
        Assert.Contains(opened, r => r.Payload is null);
    }

    [ToolFact("node", "--version")]
    public async Task JavaScript_ChecksAndOpensTheDelivery()
    {
        var receiver = new Uri(Path.Combine(Snippets, "receiver.mjs")).AbsoluteUri;
        Assert.Equal(WebhookVector.Load().Payloads, await RunAsync("node", ["--input-type=module", "-e", NodeDriver], receiver));
    }

    [ToolFact("python3", "-c", "import cryptography")]
    public async Task Python_ChecksAndOpensTheDelivery() =>
        Assert.Equal(WebhookVector.Load().Payloads, await RunAsync(Python, ["-B", "-I", "-c", PythonDriver, Snippets], string.Empty));

    private static async Task<string[]> RunAsync(string tool, string[] arguments, string receiver)
    {
        var start = new ProcessStartInfo(tool, arguments) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["RECEIVER"] = receiver;
        using var process = Process.Start(start)!;
        await process.StandardInput.WriteAsync(await File.ReadAllTextAsync(WebhookVector.File));
        process.StandardInput.Close();
        var errors = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await errors);
        return JsonSerializer.Deserialize<string[]>(output)!;
    }
}
