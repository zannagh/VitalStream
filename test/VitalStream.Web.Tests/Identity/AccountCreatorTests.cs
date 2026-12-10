// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VitalStream.Authentication;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;

namespace VitalStream.Web.Tests.Identity;

[Trait("Db", "Postgres")]
public sealed class AccountCreatorTests
{
    [PostgresFact]
    public async Task CredentialIdTakenMeanwhile_IsARefusal_NotAServerError()
    {
        await using var host = IdentityHost.Start();
        using var existing = new SoftwareAuthenticator();
        await PasskeyFlows.SeedAccountAsync(host, existing);
        var accounts = new AccountCreator(
            host.Contexts,
            new SessionStore(host.Contexts, host.TokenHashes, host.Factory.Services.GetRequiredService<SessionIntegrity>(), host.Factory.Services.GetRequiredService<ManifestAnchors>(), host.Clock),
            host.Factory.Services.GetRequiredService<OneTimeTokenIntegrity>(),
            host.Factory.Services.GetRequiredService<ManifestAnchors>(),
            host.Factory.Services.GetRequiredService<IOptions<PhoneSetupOptions>>(),
            host.Clock);
        var userId = Guid.NewGuid();
        var ceremony = new RegistrationCeremony(null!, userId, "Racer", Grant: null, GrantHash: null);

        // As if the uniqueness check had passed just before the other registration saved the same credential id.
        var duplicate = new Passkey
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            CredentialId = existing.CredentialId,
            PublicKey = existing.CosePublicKey(),
            CreatedAt = host.Clock.Now,
        };

        var issued = await accounts.CreateAsync(ceremony, duplicate, CancellationToken.None);

        Assert.Null(issued);
        await using var context = host.Contexts.For(null);
        Assert.False(await context.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == userId));
    }
}
