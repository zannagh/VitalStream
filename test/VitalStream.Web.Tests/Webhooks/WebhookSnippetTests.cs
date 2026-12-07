// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NSec.Cryptography;
using VitalStream.Authentication.Credentials;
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
        print(json.dumps([p.decode() for _, p in r.open_records(v["privateKey"], json.loads(body)) if p is not None]))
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
        console.log(JSON.stringify(openRecords(v.privateKey, JSON.parse(v.body)).filter((r) => r.payload).map((r) => r.payload.toString())));
        """;

    private static string Snippets => Path.Combine(RepositoryPaths.Root(), "docs", "snippets");

    private static string Python => Environment.GetEnvironmentVariable("VITALSTREAM_TEST_PYTHON") ?? "python3";

    [Fact]
    public void CSharp_ChecksAndOpensTheDelivery()
    {
        var v = WebhookVector.Load();
        var receiver = new WebhookReceiver(v.Secret, v.PrivateKey);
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

    [ToolFact("node", "--version")]
    public Task JavaScript_MakesAUsableKeyPair() => KeygenAsync("node", "receiver.mjs");

    [ToolFact("python3", "-c", "import cryptography")]
    public Task Python_MakesAUsableKeyPair() => KeygenAsync(Python, "receiver.py");

    [Fact]
    public void CSharp_MakesAUsableKeyPair()
    {
        var (privateKey, publicKey) = WebhookReceiver.NewKeyPair();
        Assert.True(ClientPublicKey.TryParse(publicKey, out _));
        Assert.Equal(publicKey, PublicOf(privateKey));
    }

    [ToolFact("node", "--version")]
    public Task JavaScript_PrintsTheReceiverWords() => WordsAsync("node", "receiver.mjs");

    [ToolFact("python3", "-c", "import cryptography")]
    public Task Python_PrintsTheReceiverWords() => WordsAsync(Python, "receiver.py");

    [Fact]
    public void CSharp_GivesTheReceiverWords()
    {
        var wordList = File.ReadAllText(WordList);
        foreach (var key in ReceiverWordKeys())
        {
            Assert.Equal(key.Words, WebhookReceiver.Words(key.PrivateKey, wordList));
        }
    }

    private static string WordList => Path.Combine(RepositoryPaths.Root(), "src", "VitalStream.Authentication", "Passphrases", "eff-large-wordlist.txt");

    private static List<(string PrivateKey, string PublicKey, List<string> Words)> ReceiverWordKeys() =>
        [.. JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root(), "test", "vectors", "vs1", "receiver-words.json")))
            .RootElement.GetProperty("keys").EnumerateArray()
            .Select(k => (
                Convert.ToBase64String(Convert.FromHexString(k.GetProperty("private_key").GetString()!)),
                Convert.ToBase64String(Convert.FromHexString(k.GetProperty("public_key").GetString()!)),
                k.GetProperty("words").EnumerateArray().Select(w => w.GetString()!).ToList()))];

    private static async Task WordsAsync(string tool, string script)
    {
        foreach (var key in ReceiverWordKeys())
        {
            var file = Path.Combine(Path.GetTempPath(), "vitalstream-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                await File.WriteAllTextAsync(file, key.PrivateKey + "\n");
                var start = new ProcessStartInfo(tool, [Path.Combine(Snippets, script), "words", file, WordList]) { RedirectStandardOutput = true };
                using var process = Process.Start(start)!;
                var printed = (await process.StandardOutput.ReadToEndAsync()).Trim();
                await process.WaitForExitAsync();
                Assert.Equal(string.Join(' ', key.Words), printed);
            }
            finally
            {
                File.Delete(file);
            }
        }
    }

    private static async Task KeygenAsync(string tool, string script)
    {
        var file = Path.Combine(Path.GetTempPath(), "vitalstream-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var process = Process.Start(new ProcessStartInfo(tool, [Path.Combine(Snippets, script), "keygen", file]) { RedirectStandardOutput = true })!;
            var publicKey = (await process.StandardOutput.ReadToEndAsync()).Trim();
            await process.WaitForExitAsync();
            Assert.True(ClientPublicKey.TryParse(publicKey, out _));
            Assert.Equal(publicKey, PublicOf(await File.ReadAllTextAsync(file)));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
            }
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static string PublicOf(string privateKey)
    {
        using var key = Key.Import(KeyAgreementAlgorithm.X25519, Convert.FromBase64String(privateKey.Trim()), KeyBlobFormat.RawPrivateKey);
        return Convert.ToBase64String(key.PublicKey.Export(KeyBlobFormat.RawPublicKey));
    }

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
