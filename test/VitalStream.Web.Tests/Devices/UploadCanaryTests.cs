// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Text;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.UploadTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Uploads batches (stored, replayed, refused) and fetches the manifest with all log levels on. No byte of a sample's
/// nonce or ciphertext or of the sealed data key reaches a log line, a span or a response.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class UploadCanaryTests
{
    [PostgresFact]
    public async Task Upload_LeavesNoSampleOrKeyBytesInLogsSpansOrResponses()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid(), Guid.NewGuid()], "vscanary7q9xz");
        using var owned = dataKey;
        var responses = new StringBuilder();
        foreach (var attempt in new[] { batch, batch, SyntheticBatch.Hashed(batch with { Samples = [batch.Samples[0]] }), batch with { ContentHash = new byte[32] } })
        {
            responses.Append(await (await PostAsync(phone, attempt)).Content.ReadAsStringAsync());
        }

        responses.Append(await (await phone.GetAsync("/sync/v1/manifest")).Content.ReadAsStringAsync());
        await host.Factory.DisposeAsync();

        byte[][] secrets =
        [
            .. batch.Samples.SelectMany(s => new[] { s.Ciphertext, s.Nonce }),
            batch.DataKey.HpkeEnc, batch.DataKey.WrappedDek, batch.DataKey.CommitTag,
        ];
        foreach (var text in secrets.SelectMany(b => new[] { Convert.ToBase64String(b), Base64Url.EncodeToString(b), Convert.ToHexString(b) }))
        {
            Assert.DoesNotContain(text, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(text, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(text, responses.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain("vscanary7q9xz", host.Logs.Text + host.Spans.Text + responses, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/sync/v1/batches", host.Logs.Text, StringComparison.Ordinal);
    }
}
