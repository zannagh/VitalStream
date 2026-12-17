// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Entities;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Tests.Identity;

/// <summary>The owner's step-up: a passkey sign-in at most ten minutes old, nothing else.</summary>
public sealed class OwnerStepUpFilterTests
{
    private readonly TestClock clock = new();

    [Fact]
    public async Task StepUpFilter_NeedsAPasskeySignInAtMostTenMinutesOld()
    {
        var (session, userId) = (Guid.NewGuid(), Guid.NewGuid());
        var user = new RequestUser();
        var apple = new RequestUser();
        apple.SignIn(userId, session, clock.GetUtcNow(), SignInMethod.Apple);
        var filter = new OwnerStepUpFilter();
        EndpointFilterDelegate next = _ => ValueTask.FromResult<object?>("allowed");

        Assert.IsNotType<string>(await filter.InvokeAsync(Context(user), next));
        Assert.IsNotType<string>(await filter.InvokeAsync(Context(apple), next));
        user.SignIn(userId, session, clock.GetUtcNow(), SignInMethod.Passkey);
        Assert.Equal("allowed", await filter.InvokeAsync(Context(user), next));
        clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        Assert.IsNotType<string>(await filter.InvokeAsync(Context(user), next));
    }

    private EndpointFilterInvocationContext Context(RequestUser user)
    {
        var services = new ServiceCollection().AddSingleton(user).AddSingleton<TimeProvider>(clock).BuildServiceProvider();
        return EndpointFilterInvocationContext.Create(new DefaultHttpContext { RequestServices = services });
    }
}
