import CryptoKit
import Foundation

/// The phone's side of the move to phone keys (docs/phone-keys.md §1), for the screens to drive. `prepare` checks the move
/// QR against this phone's pairing and pin, fetches and checks the server's manifest, gets the server's keys sealed to a
/// one-time key, opens and checks them, runs the test read and makes the new keys. `finish` takes the owner's typed recovery
/// groups, signs the change 2 on the account's slot (based on the server's last manifest), sends it with the seals, confirms
/// it, and stores RK. The caller asks for Face ID before `prepare`; nothing is signed or sent before `finish`.
public struct PhoneMoveFlow: Sendable {
    private let device: any DeviceRequesting
    private let gate: ManifestGate
    private let record: PairingRecord

    public init(device: any DeviceRequesting, gate: ManifestGate, record: PairingRecord) {
        self.device = device
        self.gate = gate
        self.record = record
    }

    public func prepare(_ offer: PhoneMoveOffer) async throws -> PhoneMovePrepared {
        let (oldSigned, oldPin, serverTime) = try await gate.current(for: record)
        try offer.requireFor(server: record.server.origin, account: oldPin.userId)
        let oneTime = Curve25519.KeyAgreement.PrivateKey()
        let handed: PhoneMoveHandoffAnswer = try await post(
            "sync/v1/phone-move/handoff",
            PhoneMoveHandoffRequest(moveId: offer.moveId, code: offer.code, publicKey: oneTime.publicKey.rawRepresentation))
        let current = try SignedManifest(parsing: oldSigned).manifest
        let keys = try KeyHandoff.open(
            HPKESealed(encapsulatedKey: handed.enc, ciphertext: handed.ciphertext),
            oneTimeKey: oneTime,
            context: KeyHandoffContext(
                userId: oldPin.userId, moveId: offer.moveId, oldCounter: oldPin.counter, oldManifestHash: oldPin.manifestHash),
            pinnedIdentityKey: oldPin.identityKey,
            currentGroups: current.groups)
        let samplesPath = "sync/v1/phone-move/samples?moveId=\(offer.moveId.uuidString.lowercased())"
        let answer = try JSONDecoder().decode(
            PhoneMoveTestAnswer.self, from: try await device.send(samplesPath, method: "GET", body: nil))
        try PhoneMoveTestRead.check(answer, keys: keys, userId: oldPin.userId)
        let plan = try PhoneMovePlan.make(userId: oldPin.userId, phoneId: record.deviceId, oldSigned: oldSigned, handoff: keys)
        return PhoneMovePrepared(
            moveId: offer.moveId, oldSigned: oldSigned, oldPin: oldPin, previousIdentity: keys.identity, plan: plan,
            serverTime: serverTime)
    }

    /// Signs and sends the change 2 once the owner typed back the asked groups (numbered 1 to 8), on this phone: the
    /// account's slot in `slotFolder`, based on the server's last manifest, and RK sealed to its Secure Enclave key there.
    /// Signing again after a failed send gives the same bytes. The first manifest of the phone always asks the owner for the
    /// date: it throws `askOwner(question)`; show the date, and on a yes call again with `question.answered(atMs:)`.
    public func finish(
        _ prepared: PhoneMovePrepared, typed: [Int: String], slotFolder: URL, protectedDataAvailable: Bool,
        timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        let store = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        do {
            try Self.createSlot(prepared, in: store)
        } catch PhoneManifestSigningError.slotExists {
            // An earlier attempt made it: signing again returns the bytes it stored.
        }
        try await finish(
            prepared, typed: typed, slots: store, keyStore: try .secureEnclave(folder: slotFolder),
            clock: SigningClock(now: Date(), server: prepared.serverTime, confirmation: timeConfirmation))
    }

    /// As the public `finish`, with the slot, the key store and the clock given. `slots` must hold the account's slot based
    /// on the server's last manifest (`createSlot`).
    func finish(
        _ prepared: PhoneMovePrepared, typed: [Int: String], slots: any PhoneManifestSlots, keyStore: PhoneRootKeyStore,
        clock: SigningClock
    ) async throws {
        guard prepared.confirms(typed) else {
            throw PhoneMoveRefusal.recoveryNotConfirmed
        }
        let plan = prepared.plan
        let signed = try PhoneManifestSigner.sign(
            plan.manifest, identityKey: plan.keys.identity, previousIdentityKey: prepared.previousIdentity, slots: slots,
            clock: clock)
        try keyStore.store(plan)
        let completion = plan.completion(moveId: prepared.moveId, signed: signed)
        let _: PhoneManifestReceiptAnswer = try await post("sync/v1/phone-move/complete", completion)
        try PhoneManifestSigner.confirm(signed, userId: plan.userId, slots: slots, now: clock.now)
    }

    /// The account's slot for the move, based on the server's last manifest; `slotExists` when it has one.
    static func createSlot(_ prepared: PhoneMovePrepared, in store: FilePhoneManifestSlots) throws {
        try store.create(prepared.plan.userId, base: .serverKeys(signed: prepared.oldSigned, pin: prepared.oldPin))
    }

    private func post<Body: Encodable, Answer: Decodable>(_ path: String, _ body: Body) async throws -> Answer {
        let answer = try await device.send(path, method: "POST", body: try JSONEncoder().encode(body))
        return try JSONDecoder().decode(Answer.self, from: answer)
    }
}
