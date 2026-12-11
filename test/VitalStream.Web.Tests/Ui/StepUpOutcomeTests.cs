// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Core.Tests;
using VitalStream.Web.Limits;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Ui;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Only the step-up's own refusal asks for the passphrase; any other 403 is the handler's.</summary>
public sealed class StepUpOutcomeTests
{
    [PostgresFact]
    public async Task AHandlers403_IsNotAStepUpRefusal()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var (passphrase, _) = await AccountSetupFlows.SetUpAsync(host, userId);
        await browser.UnlockThroughPageAsync(passphrase);
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        var unlocked = Assert.Single(vault.Sessions(), session => vault.IsUnlocked(session, userId));

        var held = await RunAsync(host, userId, unlocked);
        var lapsed = await RunAsync(host, userId, Guid.NewGuid());

        Assert.Equal((StatusCodes.Status403Forbidden, false), (held.Status, held.StepUpRequired));
        Assert.Equal((StatusCodes.Status403Forbidden, true), (lapsed.Status, lapsed.StepUpRequired));
    }

    private static Task<PageOutcome> RunAsync(IdentityHost host, Guid userId, Guid sessionId)
    {
        var services = host.Factory.Services;
        var user = new RequestUser();
        user.SignIn(userId, sessionId, host.Clock.GetUtcNow());
        var actions = new PageActions(
            user,
            services.GetRequiredService<KeyVault>(),
            services.GetRequiredService<IdentityLimiters>(),
            new PhoneKeyedAccount(services.GetRequiredService<BoundContextFactory>(), user),
            host.Clock);
        return actions.StepUpAsync(new DefaultHttpContext(), () => Task.FromResult(Results.StatusCode(StatusCodes.Status403Forbidden)));
    }
}
