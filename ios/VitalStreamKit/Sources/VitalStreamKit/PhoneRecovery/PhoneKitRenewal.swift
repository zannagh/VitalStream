import CryptoKit
import Foundation
import LocalAuthentication

/// A lost recovery kit, on the phone that holds the keys (docs/phone-keys.md, a new kit): after Face ID, `prepare` opens
/// every key of the current epoch and makes a change 4 with a new identity key, new group keys, a new RK and a new code
/// (the phone stays the same). `finish` takes the owner's typed groups of the new code, signs the change 4 on the
/// account's slot and sends it with the new seals; only once the server took it is the new RK stored here. A refusal
/// (frozen, or the keys changed) sets the change 4 aside and keeps the old keys; after a lost reply the server's head
/// decides.
public struct PhoneKitRenewal: Sendable {
    static let path = "sync/v1/phone-manifest/kit"
    private let device: any DeviceRequesting
    private let userId: UUID

    public init(device: any DeviceRequesting, userId: UUID) {
        self.device = device
        self.userId = userId
    }

    /// `owner` is an evaluated Face ID context. Manifests still waiting for the server are sent first.
    public func prepare(slotFolder: URL, protectedDataAvailable: Bool, owner: LAContext) async throws -> PhoneKitRenewalPrepared {
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        let pin = try await settledPin(slots, now: Date())
        let opener = try PhoneRootKeyStore.opener(folder: slotFolder, context: owner)
        return try Self.prepared(pin, try PhoneRootKeyStore.secureEnclave(folder: slotFolder).allKeys(pin: pin, opener: opener))
    }

    /// Signs and sends the change 4 once the owner typed back the asked groups (numbered 1 to 8). The first manifest of a
    /// run may ask for the date: it throws `askOwner(question)`; on a yes call again with the answer.
    public func finish(
        _ prepared: PhoneKitRenewalPrepared, typed: [Int: String], slotFolder: URL, protectedDataAvailable: Bool,
        timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        try await finish(
            prepared, typed: typed, slots: slots, keyStore: try .secureEnclave(folder: slotFolder),
            clock: SigningClock(now: Date(), server: nil, confirmation: timeConfirmation))
    }

    static func prepared(_ pin: PhoneManifestPin, _ keys: KeyHandoffKeys) throws -> PhoneKitRenewalPrepared {
        let plan = try PhoneMovePlan.renewing(pin: pin, handoff: keys)
        return PhoneKitRenewalPrepared(plan: plan, keyChange: try KeyChangeSigner.signedAhead(plan.manifest, by: keys.identity))
    }

    func finish(
        _ prepared: PhoneKitRenewalPrepared, typed: [Int: String], slots: any PhoneManifestSlots, keyStore: PhoneRootKeyStore,
        clock: SigningClock
    ) async throws {
        guard prepared.confirms(typed) else {
            throw PhoneRecoveryRefusal.newCodeNotConfirmed
        }
        let plan = prepared.plan
        let signed = try PhoneManifestSigner.sign(
            plan.manifest, identityKey: plan.keys.identity, keyChange: prepared.keyChange, slots: slots, clock: clock)
        let body = try JSONEncoder().encode(PhoneKitRenewalRequest(manifest: signed, seals: plan.seals, recovery: plan.recovery))
        do {
            _ = try await device.send(Self.path, method: "POST", body: body)
        } catch DeviceSessionError.conflict, APIError.status(409) {
            // Nothing was stored: the change 4 is set aside, and the old keys stay this phone's keys.
            try slots.update(plan.userId) { slot in
                slot = PhoneManifestSlot(base: slot.base)
            }
            throw PhoneRecoveryRefusal.refused
        } catch {
            guard try await isHead(signed) else {
                throw error
            }
        }
        try keyStore.store(plan)
        try PhoneManifestSigner.confirm(signed, userId: plan.userId, slots: slots, now: clock.now)
    }

    private func settledPin(_ slots: any PhoneManifestSlots, now: Date) async throws -> PhoneManifestPin {
        let waiting = try PhoneManifestOutbox.waiting(userId: userId, slots: slots, now: now)
        if let last = waiting.last {
            _ = try await device.send(
                "sync/v1/phone-manifest", method: "POST", body: try JSONEncoder().encode(["manifests": waiting]))
            try PhoneManifestSigner.confirm(last, userId: userId, slots: slots, now: now)
        }
        return try slots.update(userId) { slot in
            guard case .confirmed(let pin) = slot.base, slot.unconfirmed.isEmpty else {
                throw PhoneManifestSigningError.noSlot
            }
            return pin
        }
    }

    /// Whether the server names `signed` as the account's newest manifest for this phone. 404: not.
    private func isHead(_ signed: Data) async throws -> Bool {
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
