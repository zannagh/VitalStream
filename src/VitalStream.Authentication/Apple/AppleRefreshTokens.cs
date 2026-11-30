// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Crypto;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// The refresh token Apple hands out with a web link or sign-in, kept for one purpose: revoking the account's grant at
/// Apple when the account is deleted. One per account, in a file next to the manifest anchor
/// (<see cref="FileName"/>), outside Postgres and its backups, sealed (AES-256-GCM) under a key derived from the
/// instance pepper, with <c>canon("VS1","apple-refresh-token",link_id,user_id,subject)</c> as associated data: an entry
/// copied to another account or link does not open. The app's sign-in yields no refresh token, so an account linked
/// only from the app has none to revoke.
/// </summary>
public sealed class AppleRefreshTokens(IOptions<InstanceKeyOptions> options, InstanceKeys instance, TimeProvider time)
{
    public const string FileName = "apple-refresh-tokens.json";

    private const string Label = "apple-refresh-token";

    private const int TagSize = 16;

    private readonly Lock gate = new();

    private Dictionary<Guid, AppleRefreshEntry>? entries;

    private string Path => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(options.Value.AnchorFile))!, FileName);

    /// <summary>Keeps <paramref name="refreshToken"/> for the account of <paramref name="link"/>, replacing an older one.</summary>
    public void Keep(AppleAccount link, string refreshToken)
    {
        ArgumentNullException.ThrowIfNull(link);
        var key = PepperSubkey.Derive(instance.Pepper, Label);
        var plaintext = Encoding.UTF8.GetBytes(refreshToken);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize);
            var ciphertext = new byte[plaintext.Length + TagSize];
            using (var aes = new AesGcm(key, TagSize))
            {
                aes.Encrypt(nonce, plaintext, ciphertext.AsSpan(0, plaintext.Length), ciphertext.AsSpan(plaintext.Length), Aad(link.Id, link.UserId, link.Subject));
            }

            var entry = new AppleRefreshEntry
            {
                LinkId = link.Id, Subject = link.Subject, Nonce = nonce, Ciphertext = ciphertext, StoredAt = time.GetUtcNow(),
            };
            lock (gate)
            {
                Store(new Dictionary<Guid, AppleRefreshEntry>(Load()) { [link.UserId] = entry });
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    /// <summary>The account's refresh token, or null when none is kept or the entry does not open for this account.</summary>
    public string? Open(Guid userId)
    {
        AppleRefreshEntry? entry;
        lock (gate)
        {
            entry = Load().GetValueOrDefault(userId);
        }

        if (entry is null || entry.Ciphertext.Length <= TagSize || entry.Nonce.Length != AesGcm.NonceByteSizes.MaxSize)
        {
            return null;
        }

        var key = PepperSubkey.Derive(instance.Pepper, Label);
        var length = entry.Ciphertext.Length - TagSize;
        var plaintext = new byte[length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(entry.Nonce, entry.Ciphertext.AsSpan(0, length), entry.Ciphertext.AsSpan(length), plaintext, Aad(entry.LinkId, userId, entry.Subject));
            return Encoding.UTF8.GetString(plaintext);
        }
        catch (CryptographicException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    /// <summary>
    /// After the account's deletion: keeps its token, if still there (Apple did not accept the revocation), as a pending
    /// revocation whose next attempt is due at <paramref name="next"/>. Repeat-safe: an entry already pending stays as it is.
    /// </summary>
    public void MarkRevokePending(Guid userId, DateTimeOffset now, DateTimeOffset next)
    {
        lock (gate)
        {
            if (Load().GetValueOrDefault(userId) is { RevokePendingSince: null } entry)
            {
                Store(new Dictionary<Guid, AppleRefreshEntry>(Load()) { [userId] = Pending(entry, now, next, 0) });
            }
        }
    }

    /// <summary>Records a failed attempt for a pending revocation: <paramref name="attempts"/> so far, the next at <paramref name="next"/>.</summary>
    public void Reschedule(Guid userId, int attempts, DateTimeOffset next)
    {
        lock (gate)
        {
            if (Load().GetValueOrDefault(userId) is { RevokePendingSince: { } since } entry)
            {
                Store(new Dictionary<Guid, AppleRefreshEntry>(Load()) { [userId] = Pending(entry, since, next, attempts) });
            }
        }
    }

    /// <summary>The pending revocations: account, since when, attempts, and when the next is due. Changes nothing.</summary>
    public IReadOnlyList<(Guid UserId, DateTimeOffset Since, int Attempts, DateTimeOffset Next)> PendingRevokes()
    {
        lock (gate)
        {
            return [.. Load().Where(e => e.Value.RevokePendingSince is not null)
                .Select(e => (e.Key, e.Value.RevokePendingSince!.Value, e.Value.Attempts, e.Value.NextAttemptAt ?? e.Value.RevokePendingSince!.Value))];
        }
    }

    /// <summary>Forgets the account's refresh token, if any.</summary>
    public void Forget(Guid userId)
    {
        lock (gate)
        {
            if (Load().ContainsKey(userId))
            {
                Store(Load().Where(e => e.Key != userId).ToDictionary());
            }
        }
    }

    private static AppleRefreshEntry Pending(AppleRefreshEntry entry, DateTimeOffset since, DateTimeOffset next, int attempts) => new()
    {
        LinkId = entry.LinkId,
        Subject = entry.Subject,
        Nonce = entry.Nonce,
        Ciphertext = entry.Ciphertext,
        StoredAt = entry.StoredAt,
        RevokePendingSince = since,
        NextAttemptAt = next,
        Attempts = attempts,
    };

    private static byte[] Aad(Guid linkId, Guid userId, string subject) =>
        new CanonicalWriter().Add(Vs1Suite.Name).Add(Label).Add(linkId).Add(userId).Add(subject).ToArray();

    private Dictionary<Guid, AppleRefreshEntry> Load() => entries ??= DurableJsonFile.Read<AppleRefreshEntry>(Path);

    private void Store(Dictionary<Guid, AppleRefreshEntry> next)
    {
        DurableJsonFile.Write(Path, next);
        entries = next;
    }
}
