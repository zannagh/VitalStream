// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Web.Ui;

/// <summary>The sentence a notice is shown as. The group name, device and credential are added by the page.</summary>
public static class NoticeText
{
    private static readonly Dictionary<NoticeKind, string> Texts = new()
    {
        [NoticeKind.PassphraseChanged] = "The passphrase was changed.",
        [NoticeKind.GroupRotated] = "A data group got a new key.",
        [NoticeKind.KeysRotated] = "All keys were replaced, signed by the previous identity key.",
        [NoticeKind.RecoveryUsed] = "The recovery code was used to set a new passphrase.",
        [NoticeKind.RecoveryFailed] = "Someone signed in to this account tried a wrong recovery code.",
        [NoticeKind.QueueSigningKeyChanged] = "The server's queue-signing key changed.",
        [NoticeKind.ResetRequested] = "A reset of the account was requested.",
        [NoticeKind.ResetCancelled] = "A requested reset was cancelled.",
        [NoticeKind.ResetDone] = "The account was reset. Its data and keys were erased.",
        [NoticeKind.DeviceEnrolled] = "A phone was paired.",
        [NoticeKind.DeviceUnpaired] = "A phone was unpaired.",
        [NoticeKind.DeviceSecretReused] = "A phone used a replaced secret. A copy of it may be in other hands.",
        [NoticeKind.DeviceSecretConflict] = "A phone proposed a second new secret. The request was refused.",
        [NoticeKind.DeviceConfirmed] = "A phone was confirmed again after a reset.",
        [NoticeKind.HistoryResealed] = "Your phone sent a data group's history again under its keys. Nothing of that group is left under the keys from before the move.",
        [NoticeKind.HistoryRetired] = "Your phone sent a data group's history again under its keys. Records from before the move that it no longer had were deleted. Bring them back for 7 days under Security, Retired history.",
        [NoticeKind.DeletesPending] = "A phone wants to delete more samples than its daily limit. They wait for your decision.",
        [NoticeKind.ManyDeletes] = "A phone deleted many samples today.",
        [NoticeKind.UploadLimitReached] = "A phone's upload was refused because a limit was reached.",
        [NoticeKind.CredentialCreated] = "An API credential was created.",
        [NoticeKind.CredentialRevoked] = "An API credential was revoked.",
        [NoticeKind.CredentialNewNetwork] = "An API credential was used from a new network, or for the first time.",
        [NoticeKind.CredentialKeyUnusable] = "An API credential did not get a group's new key, because its stored key data failed a check.",
        [NoticeKind.CredentialsStale] = "API credentials stopped working because the keys changed. Create them again to restore access.",
        [NoticeKind.CredentialStopped] = "An API credential was stopped because the keys were replaced. Create a replacement on the API access page.",
        [NoticeKind.WebhookCreated] = "A webhook was made, or got a new secret.",
        [NoticeKind.WebhookRevoked] = "A webhook was deleted, or its old secret was retired.",
        [NoticeKind.WebhookStopped] = "A webhook was stopped because the keys were replaced. Create a replacement on the Webhooks page.",
        [NoticeKind.WebhookPaused] = "A webhook was paused because its deliveries kept failing. Resume it on the Webhooks page.",
        [NoticeKind.WebhookIdle] = "A webhook has delivered nothing for 90 days. Delete it on the Webhooks page if you no longer need it.",
        [NoticeKind.ManagementKeyCreated] = "A management key for webhooks was made.",
        [NoticeKind.ManagementKeyEnded] = "A management key for webhooks was revoked, or stopped because the keys were replaced.",
        [NoticeKind.WebhookDeletionUnclear] = "A webhook was removed, but its keys could not be told for certain, so one may still be live. Someone may have changed the database: replace all your keys.",
        [NoticeKind.BrowserReaderAdded] = "Your phone approved a browser to read your data. The Devices page lists it.",
        [NoticeKind.BrowserReaderStopped] = "A browser reader was stopped from the web. Confirm the removal on your phone.",
        [NoticeKind.RecoveryDeviceAdded] = "A device signed in with your passkey to recover your keys with the recovery code. If that was not you, freeze the phone keys on the Security page and remove the passkey.",
        [NoticeKind.RecoveryRequested] = "A device asked to recover your keys with your recovery code. It takes over in 24 hours. If that was not you, cancel it on your phone (then no recovery can start for seven days) or under Freeze the phone keys on the Security page, and give your phone a new recovery code.",
        [NoticeKind.RecoveryCancelled] = "A waiting recovery of your keys was cancelled.",
        [NoticeKind.RecoveryDone] = "Your keys were recovered on a new device. Your other phones were unpaired.",
        [NoticeKind.KitRenewalRequested] = "Your phone asked for new keys and a new recovery kit without the current code. It takes effect in 24 hours. If that was not you, your phone may be stolen: freeze the phone keys on the Security page now, then recover with your recovery kit on another phone, which cancels it.",
        [NoticeKind.KitRenewalCancelled] = "A waiting new recovery kit was cancelled.",
        [NoticeKind.KitRenewalStale] = "A waiting new recovery kit was dropped because your keys changed meanwhile.",
        [NoticeKind.PhoneKeysHandedOver] = "Your phone handed its keys to a new phone. If that was not you, freeze the phone keys on the Security page now.",
        [NoticeKind.PhoneReplaced] = "Your keys moved to a new phone. The old phone was unpaired.",
        [NoticeKind.PasskeyAdded] = "A passkey was added to your account. If that was not you, remove it on the Security page (Passkeys) and freeze the phone keys.",
        [NoticeKind.PasskeyRemoved] = "A passkey was removed from your account. If that was not you, someone signed in with another of your passkeys: remove the ones you do not know.",
        [NoticeKind.RecoveryKitRenewed] = "Your phone made new keys and a new recovery kit. The old kit no longer opens anything. If that was not you, freeze the phone keys on the Security page.",
        [NoticeKind.RecoveryCancelledOnWeb] = "A waiting recovery of your keys was cancelled on the web. If that was not you, someone has your passkey: remove it and give your phone a new recovery code. The next recovery can only be cancelled on your phone.",
        [NoticeKind.RecoveryCodeChanged] = "Your phone made a new recovery code. The old code, and any recovery waiting with it, no longer works.",
        [NoticeKind.RecoveryStale] = "A waiting recovery was dropped because your keys changed meanwhile. Start it again if you still need it.",
        [NoticeKind.PhoneKeysFrozen] = "Changes of your phone and its keys are frozen for 72 hours. Only a recovery with the recovery code can go through meanwhile.",
        [NoticeKind.AppleLinked] = "An Apple account was linked. It can now be used to sign in.",
        [NoticeKind.SignInMethodsTaggedAtUpgrade] = "An update marked your existing passkeys and Apple link as trusted. Check that you recognise every one of them.",
        [NoticeKind.WriteUnverified] = "A phone reported an API write as done, but the written sample has not come back from the phone for a day.",
        [NoticeKind.DeletionRequested] = "Deleting the account was requested. It is carried out after seven days unless cancelled.",
        [NoticeKind.DeletionCancelled] = "A requested deletion of the account was cancelled.",
        [NoticeKind.DeletionGrantsWithdrawn] = "Before the deletion was cancelled, a failed attempt to carry it out had already cut off your phones and API writes. Pair your phones again and create API credentials that write again.",
        [NoticeKind.DeletionRequestedByApple] = "Apple reported that the linked Apple account was deleted, so deleting this account was requested. Cancel it if you want to keep the account.",
        [NoticeKind.AppleRelinkNeeded] = "The deletion was cancelled after Sign in with Apple had already been revoked. Sign in with Apple cannot be set up again; sign in with a passkey.",
        [NoticeKind.AppleConsentRevoked] = "Sign in with Apple was stopped for this app. The Apple link was removed and all sessions were signed out.",
        [NoticeKind.PhoneUnpairRequested] = "Unpairing your phone that holds the keys was asked on the web. It takes effect in 24 hours unless that phone refuses it. If that was not you, someone has your passkey: refuse it on the phone (Notices, Keep this iPhone paired) and remove the passkey.",
        [NoticeKind.PhoneUnpairRefused] = "Your phone that holds the keys refused to be unpaired. It stays paired.",
        [NoticeKind.PhoneUnpairDone] = "Your phone that holds the keys was unpaired, 24 hours after it was asked on the web. To read your data again, recover your keys on a new iPhone with your recovery kit.",
        [NoticeKind.ContextDataDeleted] = "The stored location points and device events were deleted on the web. If that was not you, someone signed in with your passkey: remove the ones you do not know.",
    };

    public static string For(string kind) =>
        Enum.TryParse<NoticeKind>(kind, out var parsed) && Texts.TryGetValue(parsed, out var text) ? text : "A security event happened.";
}
