import Foundation

/// The signed bytes the server should have, read from the slot. Nothing here signs, so after a crash or a lost upload the
/// app sends the very same manifests again instead of building new ones.
enum PhoneManifestOutbox {
    /// Everything signed and not yet confirmed, oldest first. Send these after a crash between storing and sending.
    static func waiting(userId: UUID, slots: any PhoneManifestSlots) throws -> [Data] {
        try slots.update(userId) { $0.unconfirmed }
    }

    /// Everything after `counter`, confirmed or waiting, oldest first: for a server that lost manifests it had confirmed.
    /// Throws `cannotResend` when the slot no longer keeps all of them.
    static func after(counter: Int64, userId: UUID, slots: any PhoneManifestSlots) throws -> [Data] {
        try slots.update(userId) { slot in
            let kept = slot.sent + slot.unconfirmed
            let counters = try kept.map { try SignedPhoneManifest(parsing: $0).manifest.counter }
            let confirmedCounter: Int64? = if case .confirmed(let pin) = slot.base { pin.counter } else { nil }
            let firstKept = counters.first ?? (confirmedCounter ?? 0) + 1
            if counter + 1 < firstKept, let confirmedCounter, counter < confirmedCounter {
                throw PhoneManifestSigningError.cannotResend
            }
            return zip(kept, counters).filter { $0.1 > counter }.map(\.0)
        }
    }
}
