import CryptoKit
import Foundation
import LocalAuthentication

/// A lost recovery kit, on the phone that holds the keys (docs/phone-keys.md, a new kit): after Face ID, `prepare` opens
/// every key of the current epoch and makes a change 4 with a new identity key, new group keys, a new RK and a new code
/// (the phone stays the same). `finish` takes the owner's typed groups of the new code, signs the change 4 on the
/// account's slot, stores the new keys as pending beside the current ones and sends the change with the new seals; once
/// the server took it the pending keys become the phone's. Only a definite refusal (400, 403, 409, 422) sets the change
/// aside with its pending keys; anything else (a 5xx that may follow the commit, 429, no answer) leaves it to the
/// server's head (`PhoneKeyChangeSettlement`), now or after a restart. The change is never sent through the plain manifest upload.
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
        let keyStore = try PhoneRootKeyStore.secureEnclave(folder: slotFolder)
        let pin = try await settledPin(slots, keyStore: keyStore, now: Date())
        let opener = try PhoneRootKeyStore.opener(folder: slotFolder, context: owner)
        return try Self.prepared(pin, try keyStore.allKeys(pin: pin, opener: opener))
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
        // Before anything is sent: a restart from here on finds the new keys beside the old ones.
        try keyStore.storePending(plan)
        let body = try JSONEncoder().encode(PhoneKitRenewalRequest(manifest: signed, seals: plan.seals, recovery: plan.recovery))
        do {
            _ = try await device.send(Self.path, method: "POST", body: body)
        } catch DeviceSessionError.conflict, APIError.status(409) {
            try PhoneKeyChangeSettlement.setAside(userId: plan.userId, slots: slots, keyStore: keyStore)
            throw PhoneRecoveryRefusal.refused
        } catch let error as APIError where Self.refusedForSure(error) {
            // A definite refusal: the intake stored nothing.
            try PhoneKeyChangeSettlement.setAside(userId: plan.userId, slots: slots, keyStore: keyStore)
            throw error
        } catch {
            // Anything else (5xx, 429, a timeout, no answer) may come after the commit: the server's head decides, and
            // without an answer the change waits with its pending keys.
            let outcome = try await PhoneKeyChangeSettlement.settle(
                userId: plan.userId, slots: slots, keyStore: keyStore, device: device, now: clock.now)
            guard outcome == .taken else {
                throw error
            }
            return
        }
        try keyStore.promotePending(userId: plan.userId)
        try PhoneManifestSigner.confirm(signed, userId: plan.userId, slots: slots, now: clock.now)
    }

    /// After a restart or a lost reply: settles a new kit's change that waits (`PhoneKeyChangeSettlement`).
    public func settleUnfinished(slotFolder: URL, protectedDataAvailable: Bool) async throws {
        let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        _ = try await PhoneKeyChangeSettlement.settle(
            userId: userId, slots: slots, keyStore: try .secureEnclave(folder: slotFolder), device: device, now: Date())
    }

    /// Cancels a recovery that waits for this account, from the pinned phone; no new recovery may then start for a week.
    /// A waiting recovery goes before a new kit, so the owner cancels it first. False when none waits.
    public func cancelWaitingRecovery() async throws -> Bool {
        do {
            _ = try await device.send(PhoneRecoveryFlow.path, method: "DELETE", body: nil)
            return true
        } catch APIError.status(404) {
            return false
        }
    }

    /// The 4xx answers that come before the intake stores anything. 401 arrives as `unauthorized` and goes to the head.
    private static func refusedForSure(_ error: APIError) -> Bool {
        if case .status(let code) = error {
            return [400, 403, 409, 422].contains(code)
        }
        return false
    }

    private func settledPin(
        _ slots: any PhoneManifestSlots, keyStore: PhoneRootKeyStore, now: Date
    ) async throws -> PhoneManifestPin {
        _ = try await PhoneKeyChangeSettlement.settle(userId: userId, slots: slots, keyStore: keyStore, device: device, now: now)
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
}
