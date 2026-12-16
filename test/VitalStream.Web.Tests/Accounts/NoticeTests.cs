// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Accounts;

[Trait("Db", "Postgres")]
public sealed class NoticeTests
{
    [PostgresFact]
    public async Task Notices_OfAnotherAccount_CannotBeSeenOrMarked_AndMarkingNeedsAFreshPasskeySignIn()
    {
        await using var host = IdentityHost.Start();
        var aliceId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        var bobId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var alice = await IdentityFlows.SignedInAsync(host, aliceId);
        using var bob = await IdentityFlows.SignedInAsync(host, bobId);
        using var bobByApple = await IdentityFlows.SignedInAsync(host, bobId, SignInMethod.Apple);
        await AddNoticeAsync(host, aliceId);
        var notice = (await FeedAsync(alice)).GetProperty("notices")[0].GetProperty("id").GetGuid();

        Assert.Empty(await NoticeKindsAsync(bob));
        Assert.Equal(HttpStatusCode.Forbidden, (await bobByApple.PostAsync($"/account/notices/{notice}/read")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync($"/account/notices/{notice}/read")).StatusCode);
        using var signedInOnly = await IdentityFlows.SignedInAsync(host, aliceId, SignInMethod.Apple);
        Assert.Equal(HttpStatusCode.Forbidden, (await signedInOnly.PostAsync($"/account/notices/{notice}/read")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await alice.PostAsync($"/account/notices/{notice}/read")).StatusCode);
        var listed = await FeedAsync(alice);
        Assert.True(listed.GetProperty("notices")[0].GetProperty("read").GetBoolean());
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("resetDueAt").ValueKind);
        Assert.NotEqual(Guid.Empty, aliceId);
    }

    internal static async Task<List<string>> NoticeKindsAsync(Browser browser)
    {
        var notices = (await FeedAsync(browser)).GetProperty("notices");
        return [.. notices.EnumerateArray().Select(n => n.GetProperty("kind").GetString()!)];
    }

    internal static async Task<JsonElement> FeedAsync(Browser browser) =>
        await (await browser.GetAsync("/account/notices")).Content.ReadFromJsonAsync<JsonElement>();

    private static async Task AddNoticeAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        context.Notices.Add(new Notice { Id = Guid.NewGuid(), UserId = userId, Kind = NoticeKind.GroupRotated, CreatedAt = host.Clock.GetUtcNow() });
        await context.SaveChangesAsync();
    }
}
