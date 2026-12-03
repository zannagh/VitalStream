// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Webhooks;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Resumes a hook without a fresh passphrase, for tests that moved the clock past the step-up window.</summary>
internal sealed class WebhookLifecycleProbe(IdentityHost host)
{
    public async Task<bool> ResumeAsync(Guid userId, Guid id)
    {
        await using var scope = host.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<WebhookLifecycle>().SetPausedAsync(userId, id, paused: false, CancellationToken.None) == PauseOutcome.Done;
    }
}
