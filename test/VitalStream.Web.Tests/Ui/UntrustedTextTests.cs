// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Text a client chose (names, device models, notices) is data on a page, never markup.</summary>
public sealed class UntrustedTextTests
{
    private const string Hostile = "\"><img src=x onerror=alert(1)><script>alert(2)</script>";

    [PostgresFact]
    public async Task HostileNameAndDeviceModel_AreShownAsText()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        await SeedHostileAsync(host, userId);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);

        foreach (var path in new[] { "/", "/setup" })
        {
            var page = await browser.OpenAsync(path);

            Assert.DoesNotContain("<img", page.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("<script>", page.Html, StringComparison.Ordinal);
            Assert.Contains(Hostile, page.Text, StringComparison.Ordinal);
            MarkupAssert.NothingInline(page.Html);
        }
    }

    [Fact]
    public void NoPageSource_TurnsTextIntoMarkup()
    {
        var root = Path.Combine(RepositoryRoot(), "src", "VitalStream.Web");
        var sources = Directory.EnumerateFiles(Path.Combine(root, "Ui"), "*.*", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "wwwroot"), "*.js", SearchOption.AllDirectories))
            .ToList();

        Assert.NotEmpty(sources);
        string[] banned = ["MarkupString", "AddMarkupContent", "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval("];
        Assert.All(sources, file => Assert.DoesNotContain(banned, word => File.ReadAllText(file).Contains(word, StringComparison.Ordinal)));
    }

    // Found from the test output, not from the compiler's source paths: CI builds rewrite those.
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Directory.Packages.props")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The tests do not run inside the repository.");
    }

    private static async Task SeedHostileAsync(IdentityHost host, Guid userId)
    {
        var now = DateTimeOffset.UtcNow;
        var device = new Device
        {
            Id = Guid.NewGuid(), UserId = userId, Model = Hostile, OsVersion = Hostile, PublicKey = new byte[32], TokenHash = new byte[32],
            CreatedAt = now, ExpiresAt = now.AddDays(30),
        };
        await using var context = host.Contexts.For(userId);
        var user = context.Users.Single();
        user.Name = Hostile;
        context.Devices.Add(device);
        context.Notices.Add(new Notice { Id = Guid.NewGuid(), UserId = userId, Kind = NoticeKind.DeviceEnrolled, DeviceId = device.Id, CreatedAt = now });
        await context.SaveChangesAsync();
    }
}
