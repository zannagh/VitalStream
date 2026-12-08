// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Web.Tests.Identity;

/// <summary>Arranges accounts and sessions for the identity tests.</summary>
internal static class IdentityFlows
{
    /// <summary>An account written straight to the database.</summary>
    public static async Task<Guid> SeedAccountAsync(BoundContextFactory contexts, bool isOwner = false)
    {
        var userId = Guid.NewGuid();
        await using var context = contexts.For(userId);
        context.Users.Add(new User
        {
            Id = userId,
            Name = isOwner ? "Synthetic Owner" : "Synthetic Member",
            IsOwner = isOwner,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();
        return userId;
    }

    /// <summary>
    /// A browser holding a fresh session of <paramref name="userId"/>, as a sign-in would leave it: a passkey sign-in (of a
    /// passkey the test does not hold) unless <paramref name="method"/> says otherwise.
    /// </summary>
    public static async Task<Browser> SignedInAsync(IdentityHost host, Guid userId, SignInMethod method = SignInMethod.Passkey)
    {
        var store = new SessionStore(
            host.Contexts, host.TokenHashes, host.Factory.Services.GetRequiredService<SessionIntegrity>(),
            host.Factory.Services.GetRequiredService<ManifestAnchors>(), host.Clock);
        var issued = store.Create(userId, method, method == SignInMethod.Passkey ? Guid.NewGuid() : null);
        await using var context = host.Contexts.For(userId);
        context.Sessions.Add(issued.Session);
        await context.SaveChangesAsync();
        var browser = host.NewBrowser();
        browser.Session = issued.Token;
        return browser;
    }
}
