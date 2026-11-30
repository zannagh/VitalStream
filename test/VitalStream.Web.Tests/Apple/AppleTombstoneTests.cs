// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Accounts;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Apple;

/// <summary>An Apple link of a deleted account, put back from a backup with its valid tag, signs nobody in.</summary>
[Trait("Db", "Postgres")]
public sealed class AppleTombstoneTests
{
    [PostgresFact]
    public async Task RestoredAppleLink_OfADeletedAccount_SignsNobodyIn()
    {
        await using var apple = AppleHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        var subject = AppleHost.NewSubject();
        await apple.LinkDirectlyAsync(userId, subject);
        Assert.Equal("signedin", await SignInAsync(apple, subject));
        using var owner = await IdentityFlows.SignedInAsync(apple.Host, userId);
        await DeletionRequestTests.RequestAsync(owner);
        await DeletionTombstoneTests.BackUpAsync(apple.Host, userId);

        apple.Host.Clock.Advance(AccountDeletion.Delay);
        await DeletionWorkerTests.RunWorkerAsync(apple.Host);
        await DeletionTombstoneTests.RestoreAsync(apple.Host);

        Assert.Equal("notlinked", await SignInAsync(apple, subject));
    }

    private static async Task<string> SignInAsync(AppleHost apple, string subject)
    {
        using var browser = apple.Host.NewBrowser();
        var (state, nonce) = await AppleHost.StartAsync(browser);
        using var callback = await AppleHost.CallbackAsync(browser, state, apple.Code(subject, nonce));
        return AppleHost.Outcome(callback);
    }
}
