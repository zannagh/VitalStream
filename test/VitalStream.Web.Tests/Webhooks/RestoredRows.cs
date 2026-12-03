// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>A credential's rows as a database writer who kept a copy can put them back.</summary>
internal sealed record RestoredRows(ApiCredential Credential, List<KeyWrap> Wraps)
{
    public static async Task<RestoredRows> CopyAsync(IdentityHost host, Guid userId, Guid credentialId)
    {
        await using var context = host.Contexts.For(userId);
        return new RestoredRows(
            await context.ApiCredentials.AsNoTracking().SingleAsync(c => c.Id == credentialId),
            await context.KeyWraps.AsNoTracking().Where(w => w.CredentialId == credentialId).ToListAsync());
    }

    /// <summary>Puts the rows back as they were, with a planted wrap for each of <paramref name="epochs"/> (bytes of any kind).</summary>
    public async Task PutBackAsync(IdentityHost host, params int[] epochs)
    {
        await using var context = host.Contexts.For(Credential.UserId);
        await context.Notices.Where(n => n.CredentialId == Credential.Id).ExecuteUpdateAsync(u => u.SetProperty(n => n.CredentialId, (Guid?)null));
        await context.KeyWraps.Where(w => w.CredentialId == Credential.Id).ExecuteDeleteAsync();
        await context.ApiCredentials.Where(c => c.Id == Credential.Id).ExecuteDeleteAsync();
        context.ApiCredentials.Add(Credential);
        context.KeyWraps.AddRange(Wraps);
        context.KeyWraps.AddRange(epochs.Select(epoch => Planted(Wraps[0], epoch)));
        await context.SaveChangesAsync();
    }

    public static KeyWrap Planted(KeyWrap like, int epoch) => new()
    {
        Id = Guid.NewGuid(), UserId = like.UserId, Kind = like.Kind, Group = like.Group, GroupEpoch = epoch, CredentialId = like.CredentialId,
        KeyEpoch = like.KeyEpoch, Kdf = like.Kdf, Nonce = like.Nonce, Ciphertext = like.Ciphertext,
    };
}
