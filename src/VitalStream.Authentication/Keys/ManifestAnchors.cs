// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// What this server recorded per account outside Postgres (<see cref="InstanceKeyOptions.AnchorFile"/>), so that someone
/// who can write the database, or restores an older backup of it, cannot make the server vouch for an older phone manifest
/// or undo a reset, deletion, revocation or move. Every change builds a new table, writes it durably
/// (<see cref="DurableJsonFile"/>) and only then replaces the one in memory, so memory never runs ahead of the file; all of
/// it under one lock (the instance runs as one replica). Server manifests are no longer anchored; an entry may still hold
/// the last one an earlier server anchored (<see cref="AnchorEntry.Committed"/>), which keeps the account from taking a
/// phone genesis until a reset.
/// </summary>
public sealed partial class ManifestAnchors(IOptions<InstanceKeyOptions> options, TimeProvider time)
{
    private const int MaxPending = 8;

    private readonly Lock gate = new();

    private Dictionary<Guid, AnchorEntry>? entries;

    /// <summary>Whether the anchor file exists and holds what this server writes; a file that does not is marked lost.</summary>
    public bool IsUsable()
    {
        lock (gate)
        {
            try
            {
                return Load().Count > 0;
            }
            catch (Exception exception) when (exception is InvalidDataException or JsonException)
            {
                return false;
            }
        }
    }

    /// <summary>Whether the anchor file exists at all.</summary>
    public bool FileExists() => File.Exists(options.Value.AnchorFile);

    private static AnchorEntry Copy(AnchorEntry? entry) => new()
    {
        Committed = entry?.Committed,
        Pending = [.. entry?.Pending ?? []],
        ResetRequestedAt = entry?.ResetRequestedAt,
        ResetRequestIntent = entry?.ResetRequestIntent,
        ResetCarryingOut = entry?.ResetCarryingOut,
        KeysGoneAtCounter = entry?.KeysGoneAtCounter,
        PhoneOptInAt = entry?.PhoneOptInAt,
        PhoneCommitted = entry?.PhoneCommitted,
        PhonePending = [.. entry?.PhonePending ?? []],
        PhoneMove = entry?.PhoneMove,
        PhoneFrozenUntil = entry?.PhoneFrozenUntil,
        PhoneRecovery = entry?.PhoneRecovery,
        RecoveryBlockedUntil = entry?.RecoveryBlockedUntil,
        RecoveryWebCancelUsed = entry?.RecoveryWebCancelUsed ?? false,
        KitRenewal = entry?.KitRenewal,
        PhoneUnpair = entry?.PhoneUnpair,
        MovedAtCounter = entry?.MovedAtCounter,
        MovedAt = entry?.MovedAt,
        DeleteRequestedAt = entry?.DeleteRequestedAt,
        DeleteRequestIntent = entry?.DeleteRequestIntent,
        DeleteCarryingOut = entry?.DeleteCarryingOut,
        GrantsWithdrawnAt = entry?.GrantsWithdrawnAt,
        RevokedCredentials = new Dictionary<Guid, DateTimeOffset>(entry?.RevokedCredentials ?? []),
        RemovedPasskeys = new Dictionary<Guid, DateTimeOffset>(entry?.RemovedPasskeys ?? []),
        PausedWebhooks = [.. entry?.PausedWebhooks ?? []],
        LeakedManagementKeys = [.. entry?.LeakedManagementKeys ?? []],
        DeletedWebhooks = [.. entry?.DeletedWebhooks ?? []],
    };

    // An existing file that cannot be what was written is a lost one, never a fresh one. It is never written empty (Begin).
    private Dictionary<Guid, AnchorEntry> Load()
    {
        if (entries is not null)
        {
            return entries;
        }

        try
        {
            var read = DurableJsonFile.Read<AnchorEntry>(options.Value.AnchorFile);
            return entries = read.Count > 0 || !FileExists() ? read : throw new InvalidDataException("The anchor file holds no entries.");
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException)
        {
            MarkLost();
            throw;
        }
    }

    // Called under the lock with a fresh entry; a failed write leaves memory as it was.
    private void Store(Guid userId, AnchorEntry entry)
    {
        var next = new Dictionary<Guid, AnchorEntry>(Load()) { [userId] = entry };
        DurableJsonFile.Write(options.Value.AnchorFile, next);
        entries = next;
    }
}
