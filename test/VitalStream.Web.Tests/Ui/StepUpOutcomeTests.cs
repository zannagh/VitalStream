// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Limits;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Ui;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Only the step-up's own refusal asks for a fresh passkey sign-in; any other 403 is the handler's.</summary>
public sealed class StepUpOutcomeTests
{
    [PostgresFact]
    public async Task AHandlers403_IsNotAStepUpRefusal()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);

        var held = await RunAsync(host, userId, SignInMethod.Passkey);
        var lapsed = await RunAsync(host, userId, SignInMethod.Apple);

        Assert.Equal((StatusCodes.Status403Forbidden, false), (held.Status, held.StepUpRequired));
        Assert.Equal((StatusCodes.Status403Forbidden, true), (lapsed.Status, lapsed.StepUpRequired));
    }

    private static Task<PageOutcome> RunAsync(IdentityHost host, Guid userId, SignInMethod method)
    {
        var user = new RequestUser();
        user.SignIn(userId, Guid.NewGuid(), host.Clock.GetUtcNow(), method);
        var services = host.Factory.Services;
        var phoneKeyed = new PhoneKeyedAccount(services.GetRequiredService<BoundContextFactory>(), user);
        var actions = new PageActions(user, services.GetRequiredService<IdentityLimiters>(), phoneKeyed, host.Clock);
        return actions.StepUpAsync(new DefaultHttpContext(), () => Task.FromResult(Results.StatusCode(StatusCodes.Status403Forbidden)));
    }
}
