import CryptoKit
import Foundation

/// A change of keys waiting in the account's slot (a new kit's change 4) is never sent through the plain manifest
/// upload, which refuses it: only the server decides it. If its head is that change, the pending keys become the phone's
/// keys and the change is confirmed; if it holds the change as a new kit waiting its 24 hours, it keeps waiting; if neither,
/// the change never reached the server (or was cancelled) and is set aside with its pending keys. Without an answer it stays
/// waiting, and the phone keeps working with its current keys.
enum PhoneKeyChangeSettlement {
    enum Outcome: Equatable {
        /// No change of keys waited.
        case nothing
        /// The server took it: the new keys are the phone's.
        case taken
        /// The server never took it: set aside, the old keys stay.
        case setAside
        /// A new kit the server holds for 24 hours: it waits with its pending keys; the old keys keep working.
        case waiting
    }

    static func settle(
        userId: UUID, slots: any PhoneManifestSlots, keyStore: PhoneRootKeyStore, device: any DeviceRequesting, now: Date
    ) async throws -> Outcome {
        guard let change = try waitingChange(userId, slots) else {
            return .nothing
        }
        if try await isHead(change, device) {
            try keyStore.promotePending(userId: userId)
            try PhoneManifestSigner.confirm(change, userId: userId, slots: slots, now: now)
            return .taken
        }
        if try await isWaiting(change, device) {
            return .waiting
        }
        try setAside(userId: userId, slots: slots, keyStore: keyStore)
        return .setAside
    }

    /// Drops the waiting manifests and the pending keys: the server answered without taking the change.
    static func setAside(userId: UUID, slots: any PhoneManifestSlots, keyStore: PhoneRootKeyStore) throws {
        try slots.update(userId) { slot in
            slot = PhoneManifestSlot(base: slot.base)
        }
        try keyStore.discardPending(userId: userId)
    }

    /// The newest waiting manifest if it starts a new key epoch after the confirmed pin.
    static func waitingChange(_ userId: UUID, _ slots: any PhoneManifestSlots) throws -> Data? {
        try slots.update(userId) { slot -> Data? in
            guard case .confirmed(let pin) = slot.base, let last = slot.unconfirmed.last,
                  try SignedPhoneManifest(parsing: last).manifest.keyEpoch > pin.keyEpoch
            else {
                return nil
            }
            return last
        }
    }

    /// Whether the server holds `signed` as this phone's waiting new kit. 404: it holds none.
    static func isWaiting(_ signed: Data, _ device: any DeviceRequesting) async throws -> Bool {
        let data: Data
        do {
            data = try await device.send(PhoneKitRenewal.path, method: "GET", body: nil)
        } catch APIError.status(404) {
            return false
        }
        let waiting = try JSONDecoder().decode(PendingKitAnswer.self, from: data)
        return ConstantTime.equals(waiting.manifestHash, Data(SHA256.hash(data: signed)))
    }

    /// Whether the server names `signed` as the account's newest manifest for this phone. 404: another one, or none.
    static func isHead(_ signed: Data, _ device: any DeviceRequesting) async throws -> Bool {
        let data: Data
        do {
            data = try await device.send("sync/v1/phone-move/head", method: "GET", body: nil)
        } catch APIError.status(404) {
            return false
        }
        let head = try JSONDecoder().decode(PhoneManifestReceiptAnswer.self, from: data)
        return head.hash.map { ConstantTime.equals($0, Data(SHA256.hash(data: signed))) } ?? false
    }
}
