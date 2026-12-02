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
        "AppleRelinkNeeded": "Sign in with Apple was revoked. Link your Apple account again to use it.",
        "AppleConsentRevoked": "Sign in with Apple was stopped for this app. All sessions were signed out.",
    ]

    static func sentence(for kind: String) -> String {
        sentences[kind] ?? "A security event happened."
    }
}
