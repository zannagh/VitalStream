import CryptoKit
import Foundation

/// What waits in the slot after the confirmed manifest (change 0s signed and not confirmed yet), sent again before
/// anything new builds on it: by a grant's approval or stop, by turning context data on and by a new kit.
///
/// First the seals of keys made for groups the confirmed manifest does not list yet go again, so a change 0 that lists
/// them and that the server refused for want of them goes through. Then the waiting manifests go. If the server clearly
/// refuses them (400, 403, 409, 422: it stored nothing of the request), they are dropped, so the next change 0 is not
/// blocked behind bytes the server will never take; one the server's head names was taken earlier (a lost reply) and is
/// confirmed instead. Keys are never dropped here: a key made for a group stays in the key file, and turning context data
/// on again sends it again. Anything else (no answer, a 5xx, 429) leaves them waiting.
enum PhoneWaitingManifests {
    static func flush(
        userId: UUID, device: any DeviceRequesting, slots: any PhoneManifestSlots, keyStore: PhoneRootKeyStore, now: Date
    ) async throws {
        let waiting = try PhoneManifestOutbox.waiting(userId: userId, slots: slots, now: now)
        guard let last = waiting.last else {
            return
        }
        try await ContextGroupsActivation(device: device, userId: userId).resendSeals(slots: slots, store: keyStore)
        do {
            _ = try await device.send("sync/v1/phone-manifest", method: "POST", body: try JSONEncoder().encode(["manifests": waiting]))
        } catch DeviceSessionError.conflict {
            try await drop(waiting, userId: userId, device: device, slots: slots, now: now)
            throw DeviceSessionError.conflict
        } catch let error as APIError where refusedForSure(error) {
            try await drop(waiting, userId: userId, device: device, slots: slots, now: now)
            throw error
        }
        try PhoneManifestSigner.confirm(last, userId: userId, slots: slots, now: now)
    }

    /// The 4xx answers that come before the intake stores anything. 401 arrives as `unauthorized`.
    static func refusedForSure(_ error: APIError) -> Bool {
        if case .status(let code) = error {
            return [400, 403, 409, 422].contains(code)
        }
        return false
    }

    private static func drop(
        _ waiting: [Data], userId: UUID, device: any DeviceRequesting, slots: any PhoneManifestSlots, now: Date
    ) async throws {
        // A new kit's change of keys is settled by the server's head alone (PhoneKeyChangeSettlement), never dropped here.
        guard try PhoneKeyChangeSettlement.waitingChange(userId, slots) == nil else {
            return
        }
        if let taken = try await headAmong(waiting, device) {
            try PhoneManifestSigner.confirm(taken, userId: userId, slots: slots, now: now)
        }
        try slots.update(userId) { slot in
            slot.unconfirmed.removeAll()
        }
    }

    // The waiting manifest the server names as its newest for this phone, if any. 404: another one, or none.
    private static func headAmong(_ waiting: [Data], _ device: any DeviceRequesting) async throws -> Data? {
        let data: Data
        do {
            data = try await device.send("sync/v1/phone-move/head", method: "GET", body: nil)
        } catch APIError.status(404) {
            return nil
        }
        guard let hash = try JSONDecoder().decode(PhoneManifestReceiptAnswer.self, from: data).hash else {
            return nil
        }
        return waiting.last { ConstantTime.equals(hash, Data(SHA256.hash(data: $0))) }
    }
}
