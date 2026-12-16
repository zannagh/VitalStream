/// The sentence a notice kind is shown as, the same wording as the server's web page. Never carries values.
enum NoticeText {
    private static let sentences: [String: String] = [
        "PassphraseChanged": "The passphrase was changed.",
        "GroupRotated": "A data group got a new key.",
        "KeysRotated": "All keys were replaced, signed by the previous identity key.",
        "RecoveryUsed": "The recovery code was used to set a new passphrase.",
        "RecoveryFailed": "Someone signed in to this account tried a wrong recovery code.",
        "QueueSigningKeyChanged": "The server's queue-signing key changed.",
        "ResetRequested": "A reset of the account was requested.",
        "ResetCancelled": "A requested reset was cancelled.",
        "ResetDone": "The account was reset. Its data and keys were erased.",
        "DeviceEnrolled": "A phone was paired.",
        "DeviceUnpaired": "A phone was unpaired.",
        "DeviceSecretReused": "A phone used a replaced secret. A copy of it may be in other hands.",
        "DeviceSecretConflict": "A phone proposed a second new secret. The request was refused.",
        "DeviceConfirmed": "A phone was confirmed again after a reset.",
        "DeletesPending": "A phone wants to delete more samples than its daily limit. They wait for your decision.",
        "ManyDeletes": "A phone deleted many samples today.",
        "UploadLimitReached": "A phone's upload was refused because a limit was reached.",
        "CredentialCreated": "An API credential was created.",
        "CredentialRevoked": "An API credential was revoked.",
        "CredentialNewNetwork": "An API credential was used from a new network, or for the first time.",
        "CredentialKeyUnusable": "An API credential did not get a group's new key.",
        "CredentialsStale": "API credentials stopped working because the keys changed.",
        "CredentialStopped": "An API credential was stopped because the keys were replaced.",
        "AppleLinked": "An Apple account was linked. It can now be used to sign in.",
        "SignInMethodsTaggedAtUpgrade": "An update marked your existing sign-in methods as trusted. Check that you recognise them.",
        "WriteUnverified": "A phone reported an API write as done, but the written sample has not come back for a day.",
        "DeletionRequested": "Deleting the account was requested. It is carried out after seven days unless cancelled.",
        "DeletionCancelled": "A requested deletion of the account was cancelled.",
        "DeletionGrantsWithdrawn": "A failed attempt to delete the account cut off your phones and API writes. Pair again.",
        "DeletionRequestedByApple": "Apple reported that the linked Apple account was deleted, so deleting this account was requested.",
        "AppleRelinkNeeded": "Sign in with Apple was revoked and cannot be set up again. Sign in with a passkey.",
        "AppleConsentRevoked": "Sign in with Apple was stopped for this app. All sessions were signed out.",
        "KitRenewalRequested": "New keys and a new recovery kit were asked for without the current code. They take effect in 24 hours. If that was not you, freeze the phone keys on the web page, then recover with your kit.",
        "KitRenewalCancelled": "A waiting new recovery kit was cancelled.",
        "KitRenewalStale": "A waiting new recovery kit was dropped because the keys changed meanwhile.",
        "PhoneKeysHandedOver": "This phone handed its keys to a new phone.",
        "PhoneReplaced": "Your keys moved to a new phone. The old phone was unpaired.",
        "PasskeyAdded": "A passkey was added to your account. If that was not you, remove it on the web page (Security, Passkeys).",
        "PasskeyRemoved": "A passkey was removed from your account. If that was not you, remove the passkeys you do not know.",
        "HistoryResealed": "This iPhone sent a data group's history again under its keys. Nothing of it is left under the keys from before the move.",
        "HistoryRetired": "Records from before the move that this iPhone no longer had were deleted. Bring them back for 7 days on the web: Security, Retired history.",
        "RecoveryDeviceAdded": "A device signed in with your passkey to recover your keys with the recovery code.",
        "RecoveryRequested": "A device asked to recover your keys with your recovery code. It takes over in 24 hours unless it is cancelled.",
        "RecoveryCancelled": "A waiting recovery of your keys was cancelled.",
        "RecoveryCancelledOnWeb": "A waiting recovery of your keys was cancelled on the web.",
        "RecoveryDone": "Your keys were recovered on a new device. Your other phones were unpaired.",
        "RecoveryStale": "A waiting recovery was dropped because your keys changed meanwhile.",
        "RecoveryCodeChanged": "Your phone made a new recovery code. The old code no longer works.",
        "RecoveryKitRenewed": "Your phone made new keys and a new recovery kit. The old kit no longer opens anything.",
        "PhoneKeysFrozen": "Changes of your phone and its keys are frozen for 72 hours.",
        "PhoneUnpairRequested": "Unpairing the iPhone that holds your keys was asked on the web. It takes effect in 24 hours unless that iPhone keeps itself paired (Notices). If that was not you, keep it paired and remove the passkeys you do not know.",
        "PhoneUnpairRefused": "The iPhone that holds your keys refused to be unpaired. It stays paired.",
        "PhoneUnpairDone": "The iPhone that held your keys was unpaired, 24 hours after it was asked on the web.",
        "ContextDataDeleted": "The stored location points and device events were deleted on the web. If that was not you, remove the passkeys you do not know.",
    ]

    /// Security notices the phone shows as new until it dismissed them itself, whatever the web marked read: someone with
    /// the web could otherwise hide them from the phone.
    static let security: Set<String> = [
        "PasskeyAdded", "PasskeyRemoved", "RecoveryDeviceAdded", "RecoveryRequested", "RecoveryCancelled",
        "RecoveryCancelledOnWeb", "RecoveryDone", "RecoveryStale", "RecoveryCodeChanged", "RecoveryKitRenewed",
        "PhoneKeysFrozen", "PhoneKeysHandedOver", "PhoneReplaced", "KitRenewalRequested", "KitRenewalCancelled", "KitRenewalStale",
        "ContextDataDeleted", "PhoneUnpairRequested", "PhoneUnpairRefused", "PhoneUnpairDone",
    ]

    static func sentence(for kind: String) -> String {
        sentences[kind] ?? "A security event happened."
    }
}
