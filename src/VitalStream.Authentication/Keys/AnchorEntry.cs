// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// One account's anchor: the newest manifest known to be committed, and manifests signed since whose commit has not
/// been confirmed yet (oldest first, a few at most); and the account's reset as far as this server saw it: when one was
/// requested, intents written before a reset's transaction commits (finalized after it, dropped if the database does not
/// show it), and the allowance a carried-out reset gives, which alone lets a new identity key without a cross-signature
/// be anchored; and, the same way, the account's deletion request.
/// </summary>
public sealed class AnchorEntry
{
    public ManifestAnchor? Committed { get; set; }

    public List<ManifestAnchor> Pending { get; set; } = [];

    /// <summary>Gets or sets when a committed reset request was made through this server; null when none waits.</summary>
    public DateTimeOffset? ResetRequestedAt { get; set; }

    /// <summary>Gets or sets a request recorded before its transaction committed, until it is confirmed or dropped.</summary>
    public DateTimeOffset? ResetRequestIntent { get; set; }

    /// <summary>Gets or sets the request of a reset the worker is carrying out, until its transaction committed or failed.</summary>
    public DateTimeOffset? ResetCarryingOut { get; set; }

    /// <summary>Gets or sets the leave a carried-out reset gives to anchor a new identity key without a cross-signature.</summary>
    public NewIdentityAllowance? Allowance { get; set; }

    /// <summary>
    /// Gets or sets the counter of the committed manifest (0 when none) at the moment a reset was carried out and the
    /// account's keys were gone; null when no reset was recorded this way. While the committed manifest still has this
    /// counter and nothing is proposed, an account with no stored manifest really has none: the server may say so, signed
    /// (<see cref="ManifestAnchors.HoldsNoManifest"/>), instead of taking the missing manifest for a restored database.
    /// </summary>
    public long? KeysGoneAtCounter { get; set; }

    /// <summary>
    /// Gets or sets when the account opted in to phone-held keys while it had no manifest anchored. Recorded through this
    /// server only, so a database writer who flips the account's authority and removes its manifest gets no signed "no
    /// manifest" for an account the anchor never saw (see <see cref="ManifestAnchors.HoldsNoManifest"/>).
    /// </summary>
    public DateTimeOffset? PhoneOptInAt { get; set; }

    /// <summary>Gets or sets the newest committed phone-signed manifest; null before the first one.</summary>
    public PhoneAnchor? PhoneCommitted { get; set; }

    /// <summary>Gets or sets phone-signed manifests proposed since, whose commit has not been confirmed yet.</summary>
    public List<PhoneAnchor> PhonePending { get; set; } = [];

    /// <summary>Gets or sets when a committed account deletion request was made through this server; null when none waits.</summary>
    public DateTimeOffset? DeleteRequestedAt { get; set; }

    /// <summary>Gets or sets a deletion request recorded before its transaction committed, until it is confirmed or dropped.</summary>
    public DateTimeOffset? DeleteRequestIntent { get; set; }

    /// <summary>Gets or sets the request of a deletion the worker is carrying out, until its transaction committed or failed.</summary>
    public DateTimeOffset? DeleteCarryingOut { get; set; }

    /// <summary>
    /// Gets or sets when an attempt to carry out the deletion withdrew the account's grants; kept after a failed attempt,
    /// so cancelling afterwards can tell the owner to pair phones and make write credentials again.
    /// </summary>
    public DateTimeOffset? GrantsWithdrawnAt { get; set; }

    /// <summary>
    /// Gets or sets the credentials of the account revoked through this server, each with its expiry (after which the
    /// entry is forgotten: an expired credential authenticates nothing anyway). Kept outside Postgres, so rows of a
    /// revoked credential put back from an older backup are still refused (see <see cref="ManifestAnchors.IsCredentialRevoked"/>).
    /// </summary>
    public Dictionary<Guid, DateTimeOffset> RevokedCredentials { get; set; } = [];

    /// <summary>
    /// Gets or sets the passkeys the owner removed, with when: they sign nobody in, even if their rows come back. Kept for
    /// <see cref="ManifestAnchors.PasskeyRemovalMemory"/> and while the row is still in the database.
    /// </summary>
    public Dictionary<Guid, DateTimeOffset> RemovedPasskeys { get; set; } = [];

    /// <summary>
    /// Gets or sets the webhooks the owner paused. Kept outside Postgres, so a pause holds whatever the webhook's row says
    /// (see <see cref="ManifestAnchors.IsWebhookPaused"/>).
    /// </summary>
    public HashSet<Guid> PausedWebhooks { get; set; } = [];

    /// <summary>Gets or sets the webhooks the owner deleted, for good (see <see cref="ManifestAnchors.IsWebhookDeleted"/>).</summary>
    public HashSet<Guid> DeletedWebhooks { get; set; } = [];

    /// <summary>
    /// Gets or sets the management keys revoked as leaked, for good. Webhook keys they issued, or whose public key they chose,
    /// are refused even when their rows were hidden during that revoke.
    /// </summary>
    public HashSet<Guid> LeakedManagementKeys { get; set; } = [];

    /// <summary>Gets or sets the move to phone keys the owner started, until it is done or ends; null when none.</summary>
    public PhoneMoveAnchor? PhoneMove { get; set; }

    /// <summary>Gets or sets until when the owner froze changes of the phone or recovery (docs/phone-keys.md, freeze).</summary>
    public DateTimeOffset? PhoneFrozenUntil { get; set; }

    /// <summary>Gets or sets the recovery waiting its 24 hours: what it carries out, from which device, and when it was asked.</summary>
    public PhoneRecoveryAnchor? PhoneRecovery { get; set; }

    /// <summary>Gets or sets until when no recovery may start: seven days after the phone cancelled one.</summary>
    public DateTimeOffset? RecoveryBlockedUntil { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the web already cancelled a recovery or removed a recovery device that had
    /// one waiting: until the pinned phone acts (a cancel or a new code) or a recovery is carried out, the web may not do
    /// it again, so a stolen passkey cannot hold the owner's recovery back for good.
    /// </summary>
    public bool RecoveryWebCancelUsed { get; set; }

    /// <summary>Gets or sets the new kit waiting its 24 hours (sent without proof of the current code): its request's hash and time.</summary>
    public PhoneRecoveryAnchor? KitRenewal { get; set; }

    /// <summary>
    /// Gets or sets the unpairing of the phone that holds the keys, asked on the web and held 24 hours, during which the
    /// phone may refuse it; null when none waits.
    /// </summary>
    public HeldPhoneUnpair? PhoneUnpair { get; set; }

    /// <summary>
    /// Gets or sets the counter of the last server manifest when the account moved to phone keys; null while it has not.
    /// Kept for good (only a reset clears it): no server-format manifest is anchored or vouched for again, and
    /// <c>GET /sync/v1/manifest</c> answers 410. The move's transaction also erased the old identity seed and every group's
    /// private key from the database, so this mark records that they are gone.
    /// </summary>
    public long? MovedAtCounter { get; set; }

    /// <summary>Gets or sets when the move's change 2 was proposed, for the moved mark.</summary>
    public DateTimeOffset? MovedAt { get; set; }

    /// <summary>
    /// Gets or sets when the account was deleted, on a tombstone only: an entry kept under a key derived from the account
    /// id (<see cref="ManifestAnchors.TombstoneKey"/>) that holds nothing else.
    /// </summary>
    public DateTimeOffset? DeletedAt { get; set; }
}
