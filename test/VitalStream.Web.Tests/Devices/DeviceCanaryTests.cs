// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Sets up a phone, enrols a second one with a recovery QR's code (twice, as a retry), rotates the first one's
/// credential, proposes a conflicting secret and presents a replaced one after its grace, with all log levels on. No
/// enrolment code and no device secret (as text, credential or hex) reaches a log line or a span, and no secret reaches
/// a response.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class DeviceCanaryTests
{
    [PostgresFact]
    public async Task Enrolment_AndRotation_LeaveNoCodeOrSecretInLogsSpansOrResponses()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        var responses = new StringBuilder();
        var code = await RecoveryFlows.CodeAsync(browser);
        using var second = SyntheticPhone.Unenrolled(host);
        responses.Append(await (await second.EnrolForRecoveryAsync(code)).Content.ReadAsStringAsync());
        responses.Append(await (await second.EnrolForRecoveryAsync(code)).Content.ReadAsStringAsync());

        var secrets = new List<byte[]> { phone.Secret, second.Secret };
        secrets.Add(await phone.RotateAsync());
        secrets.Add(phone.Secret);
        var conflicting = RandomNumberGenerator.GetBytes(32);
        secrets.Add(conflicting);
        responses.Append(await (await phone.GetAsync("/sync/v1/notices", conflicting)).Content.ReadAsStringAsync());
        host.Clock.Advance(Authentication.Devices.DevicePolicy.RetiredGrace);
        var replaced = Authentication.Devices.DeviceCredential.Format(phone.DeviceId, secrets[2]);
        responses.Append(await (await phone.SendAsync(HttpMethod.Get, "/sync/v1/notices", replaced)).Content.ReadAsStringAsync());
        responses.Append(await (await browser.GetAsync("/account/devices")).Content.ReadAsStringAsync());
        await host.Factory.DisposeAsync();

        Assert.DoesNotContain(code, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(code, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
        foreach (var secret in secrets.SelectMany(s => new[] { Base64Url.EncodeToString(s), Convert.ToBase64String(s), Convert.ToHexString(s) }))
        {
            Assert.DoesNotContain(secret, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, responses.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("/sync/v1/notices", host.Logs.Text, StringComparison.Ordinal);
        Assert.Contains(RecoveryFlows.QrPath, host.Spans.Text, StringComparison.Ordinal);
    }
}
