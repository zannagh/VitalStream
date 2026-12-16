// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>A security event the account is told about in the app (there is no email in v1).</summary>
public enum NoticeKind
{
    PassphraseChanged,

    /// <summary>One group got a new key; <see cref="Notice.Group"/> names it.</summary>
    GroupRotated,

    /// <summary>The root, identity and group keys were replaced, signed by the previous identity key.</summary>
    KeysRotated,

    /// <summary>The recovery code was used to set a new passphrase.</summary>
    RecoveryUsed,

    /// <summary>Someone signed in to the account tried a recovery code that does not open it.</summary>
    RecoveryFailed,

    /// <summary>The instance's queue-signing key changed, and the key manifest lists the new one.</summary>
    QueueSigningKeyChanged,

    ResetRequested,

    ResetCancelled,

    /// <summary>A reset was carried out: the account's data and keys are gone.</summary>
    ResetDone,

    /// <summary>A phone enrolled; the device list shows which.</summary>
    DeviceEnrolled,

    /// <summary>A phone was unpaired, from the web or by itself.</summary>
    DeviceUnpaired,

    /// <summary>
    /// A phone presented a device secret that had already been replaced, so a copy of it is likely in other hands; the
    /// phone was unpaired (unless it was the last one while a reset is pending, then only the request was refused).
    /// </summary>
    DeviceSecretReused,

    /// <summary>A phone proposed a second next secret while the first one was still unused; the request was refused.</summary>
    DeviceSecretConflict,

    /// <summary>A phone's owner confirmed it on the phone after a reset, so it may upload again.</summary>
    DeviceConfirmed,

    /// <summary>A phone asked to delete more samples than its daily cap allows; the rest wait for the owner's decision.</summary>
    DeletesPending,

    /// <summary>A phone deleted more than 50 of its samples within a day (within its cap); one per device and day.</summary>
    ManyDeletes,

    /// <summary>A phone's upload was refused by a daily budget or the account's storage cap; one unread per device.</summary>
    UploadLimitReached,

    /// <summary>An API credential was created; <see cref="Notice.CredentialId"/> names it.</summary>
    CredentialCreated,

    /// <summary>An API credential was revoked; as leaked, its groups were rotated too (with their own notices).</summary>
    CredentialRevoked,

    /// <summary>An API credential was used from a network it had not been used from before, its first use included.</summary>
    CredentialNewNetwork,

    /// <summary>
    /// A group rotation skipped an API credential whose stored key material did not open or whose row failed the
    /// server's integrity check (corrupt or written outside the server); it does not get the group's new key.
    /// </summary>
    CredentialKeyUnusable,

    /// <summary>
    /// A full key change or recovery left the account's API credentials behind: they no longer authenticate and show
    /// as stale; making them again restores access.
    /// </summary>
    CredentialsStale,

    /// <summary>An Apple account was linked for signing in with Apple.</summary>
    AppleLinked,

    /// <summary>
    /// The upgrade that introduced row integrity tags marked the account's existing passkeys and Apple link as genuine;
    /// the owner should check them, since one added to the database before the upgrade would have been marked too.
    /// </summary>
    SignInMethodsTaggedAtUpgrade,

    /// <summary>
    /// A phone reported a queued write as applied, but the written sample has not come back in an upload within a day;
    /// <see cref="Notice.CredentialId"/> names the credential that asked for it.
    /// </summary>
    WriteUnverified,

    /// <summary>Deleting the account was requested; it is carried out after the grace unless cancelled.</summary>
    DeletionRequested,

    /// <summary>A requested account deletion was cancelled.</summary>
    DeletionCancelled,

    /// <summary>
    /// A failed attempt to carry out the deletion had already withdrawn the account's phone and write grants before the
    /// deletion was cancelled: phones must be paired again, and API credentials that write made again.
    /// </summary>
    DeletionGrantsWithdrawn,

    /// <summary>
    /// Apple reported that the Apple account linked to this account was deleted; the account's deletion was requested
    /// with the usual grace, which the owner can cancel.
    /// </summary>
    DeletionRequestedByApple,

    /// <summary>Apple reported that Sign in with Apple was stopped for the app: the Apple link was removed and every session ended.</summary>
    AppleConsentRevoked,

    /// <summary>
    /// The deletion was cancelled just as it was being carried out, after the Apple grant had already been revoked: Sign in
    /// with Apple must be linked again to be used.
    /// </summary>
    AppleRelinkNeeded,

    /// <summary>
    /// A full key replacement or recovery stopped an API credential, named by <see cref="Notice.CredentialId"/>: its key
    /// material was dropped and it needs a replacement, made from the API access page.
    /// </summary>
    CredentialStopped,

    /// <summary>A webhook was made, or got a new secret; <see cref="Notice.CredentialId"/> names its key.</summary>
    WebhookCreated,

    /// <summary>A webhook was deleted, or its former secret was retired.</summary>
    WebhookRevoked,

    /// <summary>A full key replacement or recovery stopped a webhook; it needs a replacement secret.</summary>
    WebhookStopped,

    /// <summary>A webhook was paused because its deliveries kept failing.</summary>
    WebhookPaused,

    /// <summary>A webhook has delivered nothing for 90 days; it may no longer be needed.</summary>
    WebhookIdle,

    /// <summary>A management key for webhooks was made.</summary>
    ManagementKeyCreated,

    /// <summary>A management key for webhooks was revoked, or stopped by a key change.</summary>
    ManagementKeyEnded,

    /// <summary>
    /// A deleted webhook's row was removed although nothing this server wrote named it, so its real keys may still be live.
    /// </summary>
    WebhookDeletionUnclear,

    /// <summary>The phone approved a browser as a reader of the account.</summary>
    BrowserReaderAdded,

    /// <summary>A browser reader was stopped from the web; the phone signs its removal.</summary>
    BrowserReaderStopped,

    /// <summary>A recovery device was added after a passkey sign-in: an app that may recover the keys with the recovery code.</summary>
    RecoveryDeviceAdded,

    /// <summary>The owner froze changes of the phone and the recovery for 72 hours.</summary>
    PhoneKeysFrozen,

    /// <summary>A recovery device asked to recover the keys with the recovery code; it is carried out after 24 hours.</summary>
    RecoveryRequested,

    /// <summary>A waiting recovery was cancelled.</summary>
    RecoveryCancelled,

    /// <summary>A recovery was carried out: the recovering device is the phone now, and other phones are unpaired.</summary>
    RecoveryDone,

    /// <summary>A waiting recovery was dropped: the keys changed meanwhile, or the stored request was not the one asked.</summary>
    RecoveryStale,

    /// <summary>The phone gave the account a new recovery code; the old one no longer works.</summary>
    RecoveryCodeChanged,

    /// <summary>A waiting recovery was cancelled on the web; the next one only the phone can cancel.</summary>
    RecoveryCancelledOnWeb,

    /// <summary>The phone made new keys and a new recovery kit; the old kit opens nothing any more.</summary>
    RecoveryKitRenewed,

    /// <summary>The phone asked for a new kit without the current code: it takes effect in 24 hours unless cancelled.</summary>
    KitRenewalRequested,

    /// <summary>A waiting new kit was cancelled, by the phone or by a recovery with the current code.</summary>
    KitRenewalCancelled,

    /// <summary>A waiting new kit was dropped because the keys changed meanwhile.</summary>
    KitRenewalStale,

    /// <summary>The phone handed its keys to a new phone, which may now make itself the phone.</summary>
    PhoneKeysHandedOver,

    /// <summary>The keys moved to a new phone; the old one was unpaired.</summary>
    PhoneReplaced,

    /// <summary>A passkey was added to the account.</summary>
    PasskeyAdded,

    /// <summary>A passkey was removed from the account.</summary>
    PasskeyRemoved,

    /// <summary>The phone re-sent a group's history under its keys; what it no longer had from before was deleted (undo for 7 days).</summary>
    HistoryRetired,

    /// <summary>The phone sealed a group's last record from before the move again under its keys: nothing of it is left under the old ones.</summary>
    HistoryResealed,

    /// <summary>The stored location points and device events were deleted on the web.</summary>
    ContextDataDeleted,

    /// <summary>Unpairing the phone that holds the keys was asked on the web: it takes effect in 24 hours unless that phone refuses it.</summary>
    PhoneUnpairRequested,

    /// <summary>The phone that holds the keys refused its unpairing asked on the web; it stays paired.</summary>
    PhoneUnpairRefused,

    /// <summary>The phone that holds the keys was unpaired, 24 hours after it was asked on the web.</summary>
    PhoneUnpairDone,
}
