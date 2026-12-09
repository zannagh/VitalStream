// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.CredentialGrants;

/// <summary>
/// The account's API readers and webhook keys that the phone may re-approve (docs/phone-keys.md): live, as this server wrote
/// them, with a receiver key. Null for an account whose keys the server holds.
/// </summary>
public sealed class CredentialGrantList(BoundContextFactory contexts, CredentialGuard guard, TimeProvider time)
{
    public async Task<IReadOnlyList<CredentialForPhone>?> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        if (!await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return null;
        }

        var now = time.GetUtcNow();
        var (rows, _) = await ReadableCredentials.LoadAsync(
            context.ApiCredentials.Where(c => c.RevokedAt == null && c.ExpiresAt > now), cancellationToken);
        var paused = await context.ApiCredentials.Where(c => c.PausedAt != null)
            .ToDictionaryAsync(c => c.Id, c => (c.PausedAt, c.PauseReason), cancellationToken);
        var approved = await context.CredentialGrants.ToDictionaryAsync(g => g.CredentialId, g => (g.ApprovedAt, g.Signed), cancellationToken);
        var hooks = await context.Webhooks.Where(h => h.State != WebhookState.Stopped).ToDictionaryAsync(h => h.CredentialId, h => h.Url, cancellationToken);
        var makers = await MakersAsync(context, cancellationToken);
        return [.. rows
            .Where(c => (CredentialScopes.IsReapprovable(c.Scopes, c.PublicKey) || CredentialScopes.IsPhoneWriter(c.Scopes, c.PublicKey))
                && guard.Check(c) == KeyStanding.Sound
                && (c.WebhookId is null || hooks.ContainsKey(c.Id))
                && !(paused.GetValueOrDefault(c.Id).PauseReason == CredentialPause.New && makers.GetValueOrDefault(c.Id) is { Live: false }))
            .OrderBy(c => c.CreatedAt)
            .Select(c => new CredentialForPhone(
                c.Id,
                c.Name,
                Kind(c),
                [.. CredentialScopes.AllGroups(c.Scopes).Select(TypeGroupNames.NameOf).Order(StringComparer.Ordinal)],
                c.PublicKey!,
                hooks.GetValueOrDefault(c.Id),
                paused.GetValueOrDefault(c.Id).PausedAt,
                ReasonName(paused.GetValueOrDefault(c.Id).PauseReason),
                approved.TryGetValue(c.Id, out var grant) ? grant.ApprovedAt : null,
                approved.TryGetValue(c.Id, out var earlier) ? earlier.Signed : null,
                c.ExpiresAt,
                makers.GetValueOrDefault(c.Id)?.Name))];
    }

    /// <summary>The name the phone and the owner's pages give a pause reason.</summary>
    public static string? ReasonName(CredentialPause? reason) => reason switch
    {
        CredentialPause.Move => "move",
        CredentialPause.KeyChange => "key-change",
        CredentialPause.EndedByPhone => "ended-by-phone",
        CredentialPause.New => "new",
        _ => null,
    };

    // A write client's public key is its signing key; the phone approves it with a write grant.
    private static string Kind(ApiCredential credential) =>
        credential.WebhookId is not null ? "webhook" : CredentialScopes.IsPhoneWriter(credential.Scopes, credential.PublicKey) ? "writer" : "reader";

    // Per webhook key, the management key that made its webhook: its name, and whether it is still in force. A webhook
    // never approved whose key was revoked or ran out is not offered (its key is revoked by then, or at the next sweep).
    private async Task<Dictionary<Guid, Maker>> MakersAsync(VitalStreamDbContext context, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var made = await context.Webhooks.Where(h => h.CreatedBy != null)
            .Join(context.ApiCredentials, h => h.CreatedBy, c => (Guid?)c.Id, (h, c) => new { h.CredentialId, c.Name, c.RevokedAt, c.ExpiresAt })
            .ToListAsync(cancellationToken);
        return made.ToDictionary(m => m.CredentialId, m => new Maker(m.Name, m.RevokedAt == null && m.ExpiresAt > now));
    }
}
