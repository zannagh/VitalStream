import CryptoKit
import Foundation

/// The new phone's side of a move between phones (docs/phone-keys.md, a new phone). The app is the account's recovery
/// device and shows `session.offer` as a QR code. `isHandedOver` tells when the old phone handed its upload key over.
/// `prepare` takes the owner's current kit (the code and both numbers): the code opens the account's keys as in a
/// recovery and proves the owner agrees; the handed upload key must be the pinned phone's. It makes the change 3 naming
/// this phone with the QR code's upload key, new keys and a new kit. `finish` takes the typed groups of the new code, signs
/// on a slot based on the opened manifest, co-signs with the old upload key, stores the new RK and sends the change with the
/// phone-change proof (bound to the handoff). The code itself never leaves the phone.
public struct PhoneHandoffTakeover: Sendable {
    static let path = "sync/v1/handoff"
    private let device: any DeviceRequesting
    public let session: PhoneHandoffSession

    public init(device: any DeviceRequesting, session: PhoneHandoffSession) {
        self.device = device
        self.session = session
    }

    /// Whether the old phone handed its key over for this device.
    public func isHandedOver() async throws -> Bool {
        try await handoff() != nil
    }

    /// `minKeyEpoch` and `minCounter` come from the kit, never from the server.
    public func prepare(code: RecoveryCode, minKeyEpoch: Int64, minCounter: Int64, now: Date = Date()) async throws -> PhoneHandoffPrepared {
        guard minKeyEpoch >= 1, minCounter >= 1 else {
            throw PhoneRecoveryRefusal.kitNumbersMissing
        }
        guard let handed = try await handoff() else {
            throw PhoneRecoveryRefusal.notHandedOver
        }
        let answer = try JSONDecoder().decode(
            RecoverySealAnswer.self, from: try await device.send(PhoneRecoveryFlow.path, method: "GET", body: nil))
        let opened = try RecoveryOpening.open(
            answer, code: code, userId: session.offer.accountId, minKeyEpoch: minKeyEpoch, minCounter: minCounter, now: now)
        let oldUpload = try session.open(
            HPKESealed(encapsulatedKey: handed.enc, ciphertext: handed.ciphertext), handoffId: handed.handoffId)
        guard oldUpload.publicKey.rawRepresentation == opened.pin.phone.uploadKey else {
            throw PhoneRecoveryRefusal.keysDoNotFit
        }
        let plan = try PhoneMovePlan.movingTo(
            phoneId: session.offer.deviceId, upload: session.upload, pin: opened.pin, oldSigned: opened.signed, handoff: opened.keys)
        var raw = code.key.withUnsafeBytes { Data($0) }
        defer {
            raw.resetBytes(in: 0..<raw.count)
        }
        return PhoneHandoffPrepared(
            oldPin: opened.pin, recoveryId: opened.recoveryId, handoffId: handed.handoffId, plan: plan,
            keyChange: try KeyChangeSigner.signedAhead(plan.manifest, by: opened.keys.identity), oldUpload: oldUpload,
            verifier: try RecoveryVerifier.derive(code: raw, userId: plan.userId, recoveryId: opened.recoveryId))
    }

    /// Signs, co-signs and sends the change 3 once the owner typed back the asked groups (numbered 1 to 8). The first
    /// manifest of the phone asks for the date: it throws `askOwner(question)`; on a yes call again with the answer.
    public func finish(
        _ prepared: PhoneHandoffPrepared, typed: [Int: String], slotFolder: URL, protectedDataAvailable: Bool,
        timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        let store = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        try Self.startSlot(prepared, in: store)
        try await finish(
            prepared, typed: typed, slots: store, keyStore: try .secureEnclave(folder: slotFolder),
            clock: SigningClock(now: Date(), server: nil, confirmation: timeConfirmation))
    }

    func finish(
        _ prepared: PhoneHandoffPrepared, typed: [Int: String], slots: any PhoneManifestSlots, keyStore: PhoneRootKeyStore,
        clock: SigningClock
    ) async throws {
        guard prepared.confirms(typed) else {
            throw PhoneRecoveryRefusal.newCodeNotConfirmed
        }
        let plan = prepared.plan
        let signed = try PhoneManifestSigner.sign(
            plan.manifest, identityKey: plan.keys.identity, keyChange: prepared.keyChange, slots: slots, clock: clock)
        let coSigned = try Self.coSign(signed, with: prepared.oldUpload, userId: plan.userId, slots: slots)
        try keyStore.store(plan)
        let proof = try RecoveryVerifier.phoneChangeProof(
            verifier: prepared.verifier, userId: plan.userId, recoveryId: prepared.recoveryId, handoffId: prepared.handoffId,
            manifest: coSigned)
        let body = PhoneHandoffChange(
            handoffId: prepared.handoffId, manifest: coSigned, proof: proof, seals: plan.seals, recovery: plan.recovery)
        do {
            _ = try await device.send("\(Self.path)/change", method: "POST", body: try JSONEncoder().encode(body))
        } catch DeviceSessionError.conflict, APIError.status(409) {
            throw PhoneRecoveryRefusal.refused
        }
        try PhoneManifestSigner.confirm(coSigned, userId: plan.userId, slots: slots, now: clock.now)
    }

    /// The account's slot for this move, based on the opened manifest; one an earlier attempt left on another base starts again.
    static func startSlot(_ prepared: PhoneHandoffPrepared, in store: FilePhoneManifestSlots) throws {
        let base = PhoneManifestBase.confirmed(prepared.oldPin)
        let userId = prepared.plan.userId
        do {
            try store.create(userId, base: base)
            return
        } catch PhoneManifestSigningError.slotExists {
            // Handled below.
        }
        try store.update(userId) { slot in
            if slot.base != base {
                slot = PhoneManifestSlot(base: base)
            }
        }
    }

    // The change as the slot keeps it carries the old phone's co-signature: signing again then gives the same bytes.
    private static func coSign(
        _ signed: Data, with upload: Curve25519.Signing.PrivateKey, userId: UUID, slots: any PhoneManifestSlots
    ) throws -> Data {
        guard try SignedPhoneManifest(parsing: signed).coSignature.isEmpty else {
            return signed
        }
        let coSigned = try SignedPhoneManifest.coSigned(signed, uploadKey: upload)
        try slots.update(userId) { slot in
            if let index = slot.unconfirmed.firstIndex(of: signed) {
                slot.unconfirmed[index] = coSigned
            }
        }
        return coSigned
    }

    private func handoff() async throws -> PhoneHandoffAnswer? {
        do {
            return try JSONDecoder().decode(PhoneHandoffAnswer.self, from: try await device.send(Self.path, method: "GET", body: nil))
        } catch APIError.status(404) {
            return nil
        }
    }
}
