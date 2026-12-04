import Foundation

/// The signed bytes the server should have, read from the slot. Nothing here signs, so after a crash or a lost upload the
/// app sends the very same manifests again instead of building new ones.
///
/// A waiting future-dated manifest goes only together with its correction: the waiting ones stop before the first that
/// has none after it, by the phone's clock `now`. Confirmed ones the server took once, so they always go.
enum PhoneManifestOutbox {
    /// Everything signed and not yet confirmed that can be sent, oldest first. Send these after a crash between storing
    /// and sending.
    static func waiting(userId: UUID, slots: any PhoneManifestSlots, now: Date) throws -> [Data] {
        try slots.update(userId) { try sendable($0.unconfirmed, now: now) }
    }

    /// Everything after `counter`, confirmed or waiting, oldest first: for a server that lost manifests it had confirmed.
    /// Throws `cannotResend` when the slot no longer keeps all of them.
    static func after(counter: Int64, userId: UUID, slots: any PhoneManifestSlots, now: Date) throws -> [Data] {
        try slots.update(userId) { slot in
            let kept = slot.sent + slot.unconfirmed
            let counters = try kept.map { try SignedPhoneManifest(parsing: $0).manifest.counter }
            let confirmedCounter: Int64? = if case .confirmed(let pin) = slot.base { pin.counter } else { nil }
            let firstKept = counters.first ?? (confirmedCounter ?? 0) + 1
            if counter + 1 < firstKept, let confirmedCounter, counter < confirmedCounter {
                throw PhoneManifestSigningError.cannotResend
            }
            let confirmed = zip(slot.sent, counters).filter { $0.1 > counter }.map(\.0)
            let waiting = zip(slot.unconfirmed, counters.dropFirst(slot.sent.count)).filter { $0.1 > counter }.map(\.0)
            return try confirmed + sendable(waiting, now: now)
        }
    }

    /// `list` up to the first future-dated manifest after its last correction.
    private static func sendable(_ list: [Data], now: Date) throws -> [Data] {
        let manifests = try list.map { try SignedPhoneManifest(parsing: $0).manifest }
        let open = (manifests.lastIndex { $0.change == .timeCorrection } ?? -1) + 1
        let nowMs = Int64(now.timeIntervalSince1970 * 1000)
        let future = manifests[open...].firstIndex { $0.signedAtMs - nowMs > PhoneManifestCorrections.leadMs }
        return Array(list[..<(future ?? list.count)])
    }
}
