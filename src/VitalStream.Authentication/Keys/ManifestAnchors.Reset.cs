// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// The account reset as the anchor records it. Every step that depends on a database transaction is written in two
/// parts: an intent before the commit and its finalization after, so a commit that fails leaves only an intent, which
/// gives no right and is dropped by <see cref="ReconcileReset"/> unless the database shows the step happened. Cancelling
/// and forgetting only take rights away, so they are written first. While the anchor file is lost
/// (<see cref="IsLost"/>), no reset is carried out.
/// </summary>
public sealed partial class ManifestAnchors
{
    /// <summary>How long a carried-out reset leaves to set up new keys under a new identity key.</summary>
    public static readonly TimeSpan AllowanceLifetime = TimeSpan.FromDays(14);

    /// <summary>How old a request intent must be before reconciling may drop it (its transaction may still be committing).</summary>
    public static readonly TimeSpan IntentSettle = TimeSpan.FromMinutes(5);

    private const string LostMarkerSuffix = ".lost";

    private readonly TaskCompletionSource startCheck = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private volatile bool unconfirmed;

    /// <summary>
    /// Gets a task that completes once the start's anchor file check has asked the database (whatever it found). Until
    /// then an empty or missing file proves nothing, so nothing may be concluded from the absence of a reset.
    /// </summary>
    public Task StartCheck => startCheck.Task;

    /// <summary>
    /// Gets a value indicating whether the anchor cannot be relied on: the file was found missing while accounts had
    /// manifests (a marker the operator deletes), or it was missing at start and the database has not been asked yet.
    /// </summary>
    public bool IsLost => unconfirmed || IsLostMarked;

    /// <summary>Gets a value indicating whether the lost marker exists (until the operator deletes it).</summary>
    public bool IsLostMarked => File.Exists(options.Value.AnchorFile + LostMarkerSuffix);

    /// <summary>Sets whether the start found the file missing and has not yet confirmed that the instance is fresh.</summary>
    public void SetUnconfirmed(bool value) => unconfirmed = value;

    /// <summary>Records that the start's anchor file check has asked the database. Called once by that check.</summary>
    public void CompleteStartCheck() => startCheck.TrySetResult();

    /// <summary>
    /// Records that the anchor file was found missing while accounts had manifests. Resets, recoveries and pairing stay
    /// refused until the operator, having restored the file or checked the accounts, deletes the marker.
    /// </summary>
    public void MarkLost()
    {
        var marker = options.Value.AnchorFile + LostMarkerSuffix;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(marker))!);
        File.WriteAllText(marker, "The manifest anchor file was missing while accounts had manifests. See README (manifest anchor).\n");
    }

    /// <summary>Records a reset request at <paramref name="at"/> as an intent. Call before its transaction commits.</summary>
    public void IntendResetRequest(Guid userId, DateTimeOffset at) =>
        Change(userId, entry => entry.ResetRequestedAt is null && entry.ResetRequestIntent is null, entry => entry.ResetRequestIntent = at);

    /// <summary>Makes a request intent the account's reset request. Call after its transaction committed.</summary>
    public void ConfirmResetRequest(Guid userId, DateTimeOffset at) =>
        Change(userId, entry => entry.ResetRequestIntent == at, entry => (entry.ResetRequestedAt, entry.ResetRequestIntent) = (at, null));

    /// <summary>Forgets a requested reset (cancelled, or made moot by a rotation or recovery). Call first, before the database.</summary>
    public void CancelReset(Guid userId) =>
        Change(userId, entry => entry.ResetRequestedAt is not null || entry.ResetRequestIntent is not null, entry => (entry.ResetRequestedAt, entry.ResetRequestIntent) = (null, null));

    /// <summary>
    /// Whether a reset may be carried out now: not while the anchor file is lost; then either the account has nothing
    /// anchored, or a request committed through this server is at least <paramref name="delay"/> old (a due time set in
    /// the database alone does not count). Changes nothing.
    /// </summary>
    public bool IsResetDue(Guid userId, DateTimeOffset now, TimeSpan delay)
    {
        if (IsLost)
        {
            return false;
        }

        lock (gate)
        {
            var entry = Load().GetValueOrDefault(userId);
            return entry is null || !HoldsKeys(entry) || (entry.ResetRequestedAt is { } requested && requested + delay <= now);
        }
    }

    /// <summary>
    /// Whether the account has a reset request anchored through this server that can still be cancelled: committed, and
    /// not being carried out. A held-back unpairing is valid only while this holds. Changes nothing.
    /// </summary>
    public bool HasOpenResetRequest(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId) is { ResetRequestedAt: not null, ResetCarryingOut: null };
        }
    }

    /// <summary>Whether the anchor holds anything about a reset for the account, an unsettled intent included.</summary>
    public bool HasResetState(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId) is { } entry
                && (entry.ResetRequestedAt is not null || entry.ResetRequestIntent is not null || entry.ResetCarryingOut is not null);
        }
    }

    /// <summary>Records that the due reset is being carried out. Call inside its transaction, before the commit.</summary>
    public void BeginReset(Guid userId) =>
        Change(userId, entry => entry.ResetRequestedAt is not null, entry => entry.ResetCarryingOut = entry.ResetRequestedAt);

    /// <summary>
    /// After the reset's transaction committed: the request is done, the account may anchor one new identity key without a
    /// cross-signature, bound to this reset, until <see cref="AllowanceLifetime"/> has passed, and the anchor records that
    /// the keys are gone at the committed manifest's counter (see <see cref="AnchorEntry.KeysGoneAtCounter"/>). A phone
    /// chain goes with them (<see cref="KeysGone"/>). With <paramref name="keepPhoneOptIn"/> (the account went back to
    /// awaiting its phone) the opt-in stays, or is recorded at <paramref name="now"/>, in the same write.
    /// </summary>
    public void FinishReset(Guid userId, DateTimeOffset now, bool keepPhoneOptIn = false) =>
        Change(userId, entry => entry.ResetCarryingOut is not null, entry =>
        {
            entry.Allowance = new NewIdentityAllowance(entry.ResetCarryingOut!.Value, now + AllowanceLifetime);
            KeysGone(entry, keepPhoneOptIn ? now : null);
            (entry.ResetRequestedAt, entry.ResetCarryingOut) = (null, null);
        });

    /// <summary>The accounts with an intent that has not been finalized or dropped.</summary>
    public IReadOnlyList<Guid> WithResetIntents()
    {
        lock (gate)
        {
            return [.. Load().Where(e => e.Value.ResetRequestIntent is not null || e.Value.ResetCarryingOut is not null).Select(e => e.Key)];
        }
    }

    /// <summary>
    /// Settles the account's intents against what the database holds: a request intent is confirmed only if the stored
    /// due time is exactly the one that request set (<paramref name="dueAt"/> = intent + <paramref name="delay"/>), a
    /// carried-out reset is finished only if the account's keys are gone; any other intent is dropped (fail closed). A
    /// request intent younger than <see cref="IntentSettle"/> is left alone, since its transaction may still commit.
    /// <paramref name="keepPhoneOptIn"/> as for <see cref="FinishReset"/>.
    /// </summary>
    public void ReconcileReset(Guid userId, DateTimeOffset? dueAt, bool keysGone, TimeSpan delay, DateTimeOffset now, bool keepPhoneOptIn = false)
    {
        Change(userId, entry => entry.ResetRequestIntent + IntentSettle <= now || entry.ResetCarryingOut is not null, entry =>
        {
            if (entry.ResetRequestIntent is { } intent && intent + IntentSettle <= now)
            {
                var matches = dueAt is { } due && Micros(due) == Micros(intent + delay);
                (entry.ResetRequestedAt, entry.ResetRequestIntent) = (matches ? intent : entry.ResetRequestedAt, null);
            }

            if (entry.ResetCarryingOut is { } carried)
            {
                if (keysGone)
                {
                    entry.Allowance = new NewIdentityAllowance(carried, now + AllowanceLifetime);
                    KeysGone(entry, keepPhoneOptIn ? now : null);
                    entry.ResetRequestedAt = null;
                }

                entry.ResetCarryingOut = null;
            }
        });
    }

    // Whether anything of the account's keys is anchored, in either format; without, a reset needs no anchored request.
    private static bool HoldsKeys(AnchorEntry entry) =>
        entry.Committed is not null || entry.Pending.Count > 0 || entry.PhoneCommitted is not null || entry.PhonePending.Count > 0;

    // A carried-out reset: the keys are gone at the committed server manifest's counter (0 when none), and the phone chain,
    // whose rows and pin the same transaction deleted, is forgotten with its proposals, so a chain put back into the database
    // is never vouched for again; a held unpairing of its phone ends with it. An opt-in that was used (a manifest in either format was anchored) goes too: a genesis
    // after the reset needs one recorded after it. One never used stays: the account still waits for its first phone, and
    // without it the anchor would take a server manifest for it. An account the reset sent back to awaiting its phone keeps
    // its opt-in (or has one recorded at optInAt), so no server manifest is ever taken for it and a new genesis may follow.
    private static void KeysGone(AnchorEntry entry, DateTimeOffset? optInAt)
    {
        var unusedOptIn = entry.Committed is null && entry.Pending.Count == 0 && entry.PhoneCommitted is null
            && entry.PhonePending.Count == 0 && entry.MovedAtCounter is null;
        entry.KeysGoneAtCounter = entry.Committed?.Counter ?? 0;
        entry.PhoneCommitted = null;
        entry.PhonePending.Clear();
        entry.PhoneOptInAt = unusedOptIn ? entry.PhoneOptInAt ?? optInAt : optInAt;
        (entry.PhoneMove, entry.MovedAtCounter, entry.MovedAt) = (null, null, null);
        entry.PhoneUnpair = null;
    }

    private static long Micros(DateTimeOffset time) => (time.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10;

    // Applies a change to a copy of the account's entry when it applies, and stores it durably; under the lock.
    private void Change(Guid userId, Func<AnchorEntry, bool> applies, Action<AnchorEntry> change)
    {
        lock (gate)
        {
            if (Load().GetValueOrDefault(userId) is not { } current || !applies(current))
            {
                return;
            }

            var entry = Copy(current);
            change(entry);
            Store(userId, entry);
        }
    }
}
