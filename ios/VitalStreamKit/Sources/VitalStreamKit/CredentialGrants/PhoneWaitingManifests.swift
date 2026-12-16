import CryptoKit
import Foundation

/// What waits in the slot after the confirmed manifest (change 0s signed and not confirmed yet), sent again before
/// anything new builds on it: by a grant's approval or stop, by turning context data on and by a new kit.
///
/// First the seals of keys made for groups the confirmed manifest does not list yet go again, so a change 0 that lists
/// them and that the server refused for want of them goes through. Then the waiting manifests go. They are dropped only
/// when the intake itself refused them for good (a 409 with one of its final reasons, `PhoneIntakeRefusal`) and the
/// server's head, read with a 200, names none of them; one it names was taken earlier (a lost reply) and is confirmed
/// instead. Any other answer (a 409 without the intake's reason, as the device middleware gives, 400, 403, 404, 5xx, no
/// answer) leaves them waiting: nothing shows the server judged them. Keys are never dropped here: a key made for a group
/// stays in the key file, and turning context data on again sends it again.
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
            _ = try await device.sendReadingRefusal(
                "sync/v1/phone-manifest", method: "POST", body: try JSONEncoder().encode(["manifests": waiting]))
        } catch let refusal as DeviceEndpointRefusal {
            if PhoneIntakeRefusal.isFinal(refusal) {
                try await drop(waiting, userId: userId, device: device, slots: slots, now: now)
            }
            // Callers know a refused change as the device session's conflict.
            throw DeviceSessionError.conflict
        }
        try PhoneManifestSigner.confirm(last, userId: userId, slots: slots, now: now)
    }

    private static func drop(
        _ waiting: [Data], userId: UUID, device: any DeviceRequesting, slots: any PhoneManifestSlots, now: Date
    ) async throws {
        // A new kit's change of keys is settled by the server's head alone (PhoneKeyChangeSettlement), never dropped here.
        guard try PhoneKeyChangeSettlement.waitingChange(userId, slots) == nil, let head = await head(device) else {
            return
        }
        if let taken = waiting.last(where: { ConstantTime.equals(head, Data(SHA256.hash(data: $0))) }) {
            try PhoneManifestSigner.confirm(taken, userId: userId, slots: slots, now: now)
        }
        try slots.update(userId) { slot in
            slot.unconfirmed.removeAll()
        }
    }

    // The hash of the newest manifest the server holds for this phone, from a 200 only: any other answer (a 404 for
    // another phone or a head the anchor does not vouch for, no answer) is nil, and nothing is dropped.
    private static func head(_ device: any DeviceRequesting) async -> Data? {
        guard let data = try? await device.send("sync/v1/phone-move/head", method: "GET", body: nil) else {
            return nil
        }
        return (try? JSONDecoder().decode(PhoneManifestReceiptAnswer.self, from: data))?.hash
    }
}
