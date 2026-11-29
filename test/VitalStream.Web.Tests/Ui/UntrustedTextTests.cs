// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Text a client chose (names, device models, credential names) is data on a page, never markup.</summary>
public sealed class UntrustedTextTests
{
    private const string Hostile = "\"><img src=x onerror=alert(1)><script>alert(2)</script>";

    [PostgresFact]
    public async Task HostileClientText_IsShownAsText()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        await SeedHostileAsync(host, userId);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);

        foreach (var path in new[] { "/", "/setup", "/devices" })
        {
            var page = await browser.OpenAsync(path);

            Assert.DoesNotContain("<img", page.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("<script>", page.Html, StringComparison.Ordinal);
            Assert.Contains(Hostile, page.Text, StringComparison.Ordinal);
            MarkupAssert.NothingInline(page.Html);
        }

        Assert.Contains("credential " + Hostile, (await browser.OpenAsync("/")).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void NoPageSource_TurnsTextIntoMarkup()
    {
        var root = Path.Combine(RepositoryPaths.Root(), "src", "VitalStream.Web");
        var sources = Directory.EnumerateFiles(Path.Combine(root, "Ui"), "*.*", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "wwwroot"), "*.js", SearchOption.AllDirectories))
            .ToList();

        Assert.NotEmpty(sources);
        string[] banned = ["MarkupString", "AddMarkupContent", "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval("];
        Assert.All(sources, file => Assert.DoesNotContain(banned, word => File.ReadAllText(file).Contains(word, StringComparison.Ordinal)));
    }

    private static async Task SeedHostileAsync(IdentityHost host, Guid userId)
    {
        var now = DateTimeOffset.UtcNow;
        var device = new Device
        {
            Id = Guid.NewGuid(), UserId = userId, Model = Hostile, OsVersion = Hostile, PublicKey = new byte[32], TokenHash = new byte[32],
            CreatedAt = now, ExpiresAt = now.AddDays(30),
        };
        var credential = new ApiCredential
        {
            Id = Guid.NewGuid(), UserId = userId, Name = "credential " + Hostile, Verifier = new byte[32], Scopes = [],
            CreatedAt = now, ExpiresAt = now.AddDays(30),
        };
        await using var context = host.Contexts.For(userId);
        var user = context.Users.Single();
        user.Name = Hostile;
        context.Devices.Add(device);
        context.ApiCredentials.Add(credential);
        context.Notices.Add(new Notice { Id = Guid.NewGuid(), UserId = userId, Kind = NoticeKind.CredentialCreated, CredentialId = credential.Id, CreatedAt = now });
        context.Notices.Add(new Notice { Id = Guid.NewGuid(), UserId = userId, Kind = NoticeKind.DeviceEnrolled, DeviceId = device.Id, CreatedAt = now });
        await context.SaveChangesAsync();
    }
}
