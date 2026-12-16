// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Writes;

/// <summary>
/// A write-only credential of a server-keyed account, stored as the server once made it: no web route makes one any
/// more. It goes with the server-keyed write path.
/// </summary>
internal static class ServerKeyedWriters
{
    /// <summary>Stores the credential with its tag and write grant, and returns its id and the credential text.</summary>
    public static async Task<(Guid Id, string Credential)> SeedAsync(IdentityHost host, Guid userId, CredentialRequest request)
    {
        var scopes = CredentialScopes.From(request) ?? throw new InvalidOperationException("The test asked for scopes the server refuses.");
        if (CredentialScopes.ReadGroups(scopes).Count > 0)
        {
            throw new InvalidOperationException("A server-keyed credential that reads needs wraps; only write clients are seeded.");
        }

        var secret = RandomNumberGenerator.GetBytes(ApiCredentialToken.SecretBytes);
        await using var context = host.Contexts.For(userId);
        var epoch = await context.Users.Select(u => u.KeyEpoch).SingleAsync();

        // Whole milliseconds, as the tag keeps it.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(host.Clock.GetUtcNow().ToUnixTimeMilliseconds());
        var credential = new ApiCredential
        {
            Id = Guid.NewGuid(), UserId = userId, Name = request.Name!, Scopes = scopes, KeyEpoch = epoch, CreatedAt = now,
            ExpiresAt = now.AddDays(request.ExpiresInDays ?? CredentialPolicy.DefaultLifetimeDays), Verifier = [],
        };
        credential.Verifier = CredentialWraps.ComputeVerifier(secret, credential.Id);
        credential.RowMac = host.Factory.Services.GetRequiredService<CredentialIntegrity>().Tag(credential);
        host.Factory.Services.GetRequiredService<WriteGrants>().Grant(credential.Id, userId);
        context.ApiCredentials.Add(credential);
        await context.SaveChangesAsync();
        return (credential.Id, ApiCredentialToken.Format(credential.Id, secret));
    }
}
