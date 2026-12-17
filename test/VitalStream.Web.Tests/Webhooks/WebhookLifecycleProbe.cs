// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Webhooks;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Pauses and resumes a hook as a management key does: a resume never undoes the owner's pause.</summary>
internal sealed class WebhookLifecycleProbe(IdentityHost host)
{
    public async Task<bool> PauseAsync(Guid userId, Guid id)
    {
        await using var scope = host.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<WebhookLifecycle>().SetPausedByKeyAsync(userId, id, paused: true, CancellationToken.None) == PauseOutcome.Done;
    }

    public async Task<bool> ResumeAsync(Guid userId, Guid id)
    {
        await using var scope = host.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<WebhookLifecycle>().SetPausedByKeyAsync(userId, id, paused: false, CancellationToken.None) == PauseOutcome.Done;
    }
}
