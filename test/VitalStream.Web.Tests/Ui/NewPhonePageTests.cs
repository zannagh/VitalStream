// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;

namespace VitalStream.Web.Tests.Ui;

/// <summary>"Recover on a new iPhone": the recovery QR for a phone-keyed account after a passkey sign-in, and nothing else.</summary>
[Trait("Db", "Postgres")]
public sealed class NewPhonePageTests
{
    [PostgresFact]
    public async Task NewPhonePage_ShowsTheRecoveryQr_OnlyAfterAFreshPasskeySignIn_OnAPhoneKeyedAccount()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var apple = await IdentityFlows.SignedInAsync(host, moved.UserId, SignInMethod.Apple);
        using var serverKeyed = await IdentityFlows.SignedInAsync(host, await IdentityFlows.SeedAccountAsync(host.Contexts));

        var security = await moved.Browser.OpenAsync("/security");
        var shown = await moved.Browser.OpenAsync("/security/new-iphone");
        var byApple = await apple.OpenAsync("/security/new-iphone");
        var none = await serverKeyed.OpenAsync("/security/new-iphone");

        Assert.Contains("/security/new-iphone", security.Text, StringComparison.Ordinal);
        Assert.Contains("<svg class=\"qr\"", shown.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("<svg class=\"qr\"", byApple.Text, StringComparison.Ordinal);
        Assert.Contains("passkey sign-in from the last 10 minutes", byApple.Text, StringComparison.Ordinal);
        Assert.Contains("nothing to recover", none.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("<svg class=\"qr\"", none.Text, StringComparison.Ordinal);
    }
}
