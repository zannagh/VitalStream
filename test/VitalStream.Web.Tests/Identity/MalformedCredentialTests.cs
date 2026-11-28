// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Formats.Cbor;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;

namespace VitalStream.Web.Tests.Identity;

/// <summary>Whatever a hostile client sends as a credential, the answer is a plain 400, never a server error.</summary>
[Trait("Db", "Postgres")]
public sealed class MalformedCredentialTests
{
    [PostgresTheory]
    [InlineData("attestation is not CBOR")]
    [InlineData("attestation without authData")]
    [InlineData("client data is not JSON")]
    [InlineData("no response")]
    [InlineData("empty raw id")]
    [InlineData("unsupported key algorithm")]
    [InlineData("key point of the wrong size")]
    [InlineData("key that is not CBOR")]
    public async Task MalformedRegistration_Is400(string broken)
    {
        await using var host = IdentityHost.Start();
        using var browser = host.NewBrowser();
        using var authenticator = new SoftwareAuthenticator();
        var started = await PasskeyFlows.StartClaimAsync(browser, await host.SetupTokenAsync());
        authenticator.AttestedKeyOverride = BrokenKey(broken);
        var credential = authenticator.Create(started.GetProperty("options"));
        BreakRegistration(credential, broken);

        using var response = await browser.PostAsync("/auth/register", PasskeyFlows.Finish(started, credential));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [PostgresTheory]
    [InlineData("signature is garbage")]
    [InlineData("authenticator data is truncated")]
    [InlineData("client data is not JSON")]
    [InlineData("no response")]
    public async Task MalformedAssertion_Is400(string broken)
    {
        await using var host = IdentityHost.Start();
        using var authenticator = await LoginTests.ClaimedAsync(host);
        using var browser = host.NewBrowser();
        var started = await PasskeyFlows.StartLoginAsync(browser);
        var credential = authenticator.Get(started.GetProperty("options"));
        var response = credential["response"]!.AsObject();
        switch (broken)
        {
            case "signature is garbage":
                response["signature"] = SoftwareAuthenticator.Encode(RandomNumberGenerator.GetBytes(71));
                break;
            case "authenticator data is truncated":
                response["authenticatorData"] = SoftwareAuthenticator.Encode(RandomNumberGenerator.GetBytes(10));
                break;
            case "client data is not JSON":
                response["clientDataJSON"] = SoftwareAuthenticator.Encode([0xff, 0x00, 0x7b]);
                break;
            default:
                credential["response"] = null;
                break;
        }

        using var answer = await browser.PostAsync("/auth/login", PasskeyFlows.Finish(started, credential));

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
    }

    [PostgresTheory]
    [InlineData("key point of the wrong size")]
    [InlineData("unknown key type")]
    [InlineData("unsupported key algorithm")]
    public async Task StoredKeyTheLibraryCannotUse_Is400(string broken)
    {
        await using var host = IdentityHost.Start();
        using var authenticator = new SoftwareAuthenticator();
        var userId = await PasskeyFlows.SeedAccountAsync(host.Contexts, authenticator);
        await using (var context = host.Contexts.For(userId))
        {
            var key = BrokenKey(broken)!;
            await context.Passkeys.ExecuteUpdateAsync(u => u.SetProperty(p => p.PublicKey, key));
        }

        using var response = await PasskeyFlows.LoginAsync(host.NewBrowser(), authenticator);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static byte[]? BrokenKey(string broken)
    {
        var writer = new CborWriter(CborConformanceMode.Lax);
        switch (broken)
        {
            case "unsupported key algorithm":
                writer.WriteStartMap(3);
                writer.WriteInt32(1);
                writer.WriteInt32(2);
                writer.WriteInt32(3);
                writer.WriteInt32(-999);
                writer.WriteInt32(-1);
                writer.WriteInt32(1);
                writer.WriteEndMap();
                return writer.Encode();
            case "key point of the wrong size":
                writer.WriteStartMap(5);
                writer.WriteInt32(1);
                writer.WriteInt32(2);
                writer.WriteInt32(3);
                writer.WriteInt32(-7);
                writer.WriteInt32(-1);
                writer.WriteInt32(1);
                writer.WriteInt32(-2);
                writer.WriteByteString(new byte[5]);
                writer.WriteInt32(-3);
                writer.WriteByteString(new byte[5]);
                writer.WriteEndMap();
                return writer.Encode();
            case "unknown key type":
                writer.WriteStartMap(2);
                writer.WriteInt32(1);
                writer.WriteInt32(99);
                writer.WriteInt32(3);
                writer.WriteInt32(-7);
                writer.WriteEndMap();
                return writer.Encode();
            case "key that is not CBOR":
                return [0xff, 0xff, 0xff];
            default:
                return null;
        }
    }

    private static void BreakRegistration(JsonObject credential, string broken)
    {
        var response = credential["response"]!.AsObject();
        switch (broken)
        {
            case "attestation is not CBOR":
                response["attestationObject"] = SoftwareAuthenticator.Encode(RandomNumberGenerator.GetBytes(40));
                break;
            case "attestation without authData":
                var writer = new CborWriter(CborConformanceMode.Lax);
                writer.WriteStartMap(1);
                writer.WriteTextString("fmt");
                writer.WriteTextString("none");
                writer.WriteEndMap();
                response["attestationObject"] = SoftwareAuthenticator.Encode(writer.Encode());
                break;
            case "client data is not JSON":
                response["clientDataJSON"] = SoftwareAuthenticator.Encode([0xff, 0x00, 0x7b]);
                break;
            case "no response":
                credential["response"] = null;
                break;
            case "empty raw id":
                credential["rawId"] = string.Empty;
                break;
        }
    }
}
