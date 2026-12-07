import Foundation

/// Why the phone will not sign or confirm a manifest.
public enum PhoneManifestSigningError: Error, Equatable, Sendable {
    /// A different manifest with this counter already waits for the server's confirmation.
    case awaitingConfirmation
    /// 16 manifests already wait for the server's confirmation.
    case tooManyWaiting
    /// The owner must say whether this date is right. Show the question, then sign again with the answer.
    case askOwner(TimeQuestion)
    /// The last manifest is future-dated: only a time correction may be signed.
    case needsCorrection
    /// Manifests that are not future-dated wait before the future ones. Send these alone; once the server confirms them,
    /// correct the time again.
    case confirmGoodFirst([Data])
    /// The last good manifest is less than a day before a future-dated one, so no correction time fits. Try again later.
    case correctionTooEarly
    /// There is no future-dated manifest to correct.
    case nothingToCorrect
    /// The phone's clock cannot be used.
    case clockUnusable
    /// Signing would leave more future-dated manifests than one correction may repair. Correct the clock first.
    case tooManyFuture
    /// The server confirmed a manifest this phone does not have waiting.
    case notWaiting
    /// The server lost more confirmed manifests than the phone keeps. Only a new phone set-up can go on.
    case cannotResend
    /// There is no signing state for the account.
    case noSlot
    /// The account already has signing state.
    case slotExists
    /// A new account needs the server's answer that it holds no manifest for it (`NoServerManifest`).
    case newAccountUnproven
    /// Setting an old slot aside needs the owner's fresh "yes, this account was reset" (`OwnerResetConfirmation`).
    case resetUnconfirmed
    /// The phone's slot key cannot be read now, for example before the first unlock after a restart. Try again later: the
    /// slot is not lost.
    case slotKeyUnavailable
    /// The slot key failed to open again and again while the phone was unlocked, on more than one day (`SlotKeyFailures`):
    /// it never will. Every slot sealed to it counts as lost; only the recovery code helps.
    case slotKeyLost
    /// The slot folder cannot be used now, for example before the first unlock. Try again later: nothing changed.
    case slotStoreUnavailable
    /// The new slot or key file is in place, but the folder could not be flushed to the drive. Signing again returns the
    /// stored bytes; nothing must be signed anew.
    case writtenNotFlushed
    /// The signing state cannot be opened: another phone's key, a restored copy, or changed bytes. It counts as lost, never
    /// as a new account; only the recovery code helps.
    case slotUnreadable
}
