import CryptoKit
import Foundation

/// The phone's side of the move to phone keys (docs/phone-keys.md §1), for the screens to drive. `prepare` checks that the
/// server lets the account move, checks the move QR against this phone's pairing and pin, fetches and checks the server's
/// manifest, gets the server's keys sealed to a one-time key, opens and checks them, runs the test read and makes the new
/// keys. `finish` takes the owner's typed recovery groups, signs the change 2 on the account's slot (based on the server's
/// last manifest), stores RK, sends the change 2 with the seals and confirms it. The caller asks for Face ID before
/// `prepare`; nothing is signed or sent before `finish`.
public struct PhoneMoveFlow: Sendable {
    private let device: any DeviceRequesting
    private let gate: ManifestGate
    private let record: PairingRecord

    public init(device: any DeviceRequesting, gate: ManifestGate, record: PairingRecord) {
        self.device = device
        self.gate = gate
        self.record = record
    }

    /// Whether the server lets this account move to phone keys (unsigned; the server checks it at every step too).
    public func isAllowed() async throws -> Bool {
        try await gate.current(for: record).moveAllowed
    }

    public func prepare(_ offer: PhoneMoveOffer) async throws -> PhoneMovePrepared {
        let server = try await gate.current(for: record)
        guard server.moveAllowed else {
            throw PhoneMoveRefusal.notAllowed
        }
        try offer.requireFor(server: record.server.origin, account: server.pin.userId)
        let keys = try await handOff(offer, server)
        let samplesPath = "sync/v1/phone-move/samples?moveId=\(offer.moveId.uuidString.lowercased())"
        let answer = try JSONDecoder().decode(
            PhoneMoveTestAnswer.self, from: try await device.send(samplesPath, method: "GET", body: nil))
        try PhoneMoveTestRead.check(answer, keys: keys, userId: server.pin.userId)
        let plan = try PhoneMovePlan.make(
            userId: server.pin.userId, phoneId: record.deviceId, oldSigned: server.signed, handoff: keys)
        // The old identity key signs its part of the change now, so it is not kept for later.
        return PhoneMovePrepared(
            moveId: offer.moveId, oldSigned: server.signed, oldPin: server.pin,
            keyChange: try KeyChangeSigner.signedAhead(plan.manifest, by: keys.identity), plan: plan,
            serverTime: server.serverTime)
    }

    /// Signs and sends the change 2 once the owner typed back the asked groups (numbered 1 to 8), on this phone: the
    /// account's slot in `slotFolder`, based on the server's last manifest, and RK sealed to its Secure Enclave key there.
    /// Signing again after a failed send gives the same bytes; a change 2 of an earlier move that never took effect is set
    /// aside first. The first manifest of the phone always asks the owner for the date: it throws `askOwner(question)`;
    /// show the date, and on a yes call again with `question.answered(atMs:)`.
    public func finish(
        _ prepared: PhoneMovePrepared, typed: [Int: String], slotFolder: URL, protectedDataAvailable: Bool,
        timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        let store = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        try Self.startSlot(prepared, in: store)
        try await finish(
            prepared, typed: typed, slots: store, keyStore: try .secureEnclave(folder: slotFolder),
            clock: SigningClock(now: Date(), server: prepared.serverTime, confirmation: timeConfirmation))
    }

    /// After the app stopped while its change 2 waited (a lost reply, a restart): asks the server whether that change 2 is
    /// now the account's manifest for this phone, and confirms it if so. True when this phone holds the account's keys,
    /// moved now or before.
    public func settleUnfinished(slotFolder: URL, protectedDataAvailable: Bool) async throws -> Bool {
        guard let userId = try gate.pinnedUserId(for: record) else {
            return false
        }
        let store = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        return try await settle(userId, in: store, now: Date())
    }

    /// As the public `finish`, with the slot, the key store and the clock given. `slots` must hold the account's slot based
    /// on the server's last manifest (`startSlot`).
    func finish(
        _ prepared: PhoneMovePrepared, typed: [Int: String], slots: any PhoneManifestSlots, keyStore: PhoneRootKeyStore,
        clock: SigningClock
    ) async throws {
        guard prepared.confirms(typed) else {
            throw PhoneMoveRefusal.recoveryNotConfirmed
        }
        let plan = prepared.plan
        let signed = try PhoneManifestSigner.sign(
            plan.manifest, identityKey: plan.keys.identity, keyChange: prepared.keyChange, slots: slots, clock: clock)
        try keyStore.store(plan)
        do {
            let completion = plan.completion(moveId: prepared.moveId, signed: signed)
            let _: PhoneManifestReceiptAnswer = try await post("sync/v1/phone-move/complete", completion)
        } catch {
            // The switch may have committed with its reply lost: the move is then gone (404) or done (409).
            guard try await isServerHead(signed) else {
                throw error
            }
        }
        try PhoneManifestSigner.confirm(signed, userId: plan.userId, slots: slots, now: clock.now)
    }

    /// Confirms the waiting change 2 of `userId` if the server names it as this phone's manifest. True when this phone's
    /// slot holds the account's keys: so confirmed now, or before.
    func settle(_ userId: UUID, in store: FilePhoneManifestSlots, now: Date) async throws -> Bool {
        guard FileManager.default.fileExists(atPath: store.file(userId).path) else {
            return false
        }
        let (moved, waiting) = try store.update(userId) { slot -> (Bool, Data?) in
            if case .confirmed = slot.base {
                return (true, nil)
            }
            return (false, slot.unconfirmed.last)
        }
        guard !moved else {
            return true
        }
        guard let waiting,
              try SignedPhoneManifest(parsing: waiting).manifest.change == .handover,
              try await isServerHead(waiting)
        else {
            return false
        }
        try PhoneManifestSigner.confirm(waiting, userId: userId, slots: store, now: now)
        return true
    }

    /// The account's slot for this move, based on the server's last manifest. A slot an earlier move left (another server
    /// manifest, or a change 2 with other keys) starts again: the server still serves its own manifest, so that change 2
    /// never took effect. A slot of phone keys is never touched.
    static func startSlot(_ prepared: PhoneMovePrepared, in store: FilePhoneManifestSlots) throws {
        let userId = prepared.plan.userId
        let base = PhoneManifestBase.serverKeys(signed: prepared.oldSigned, pin: prepared.oldPin)
        do {
            try store.create(userId, base: base)
            return
        } catch PhoneManifestSigningError.slotExists {
            // Handled below.
        }
        try store.update(userId) { slot in
            guard case .serverKeys = slot.base else {
                throw PhoneManifestSigningError.slotExists
            }
            let identity = prepared.plan.manifest.identityKey
            let ours = try slot.unconfirmed.allSatisfy { try SignedPhoneManifest(parsing: $0).manifest.identityKey == identity }
            if slot.base != base || !ours {
                slot = PhoneManifestSlot(base: base)
            }
        }
    }

    private func handOff(_ offer: PhoneMoveOffer, _ server: ServerKeysNow) async throws -> KeyHandoffKeys {
        let oneTime = Curve25519.KeyAgreement.PrivateKey()
        let handed: PhoneMoveHandoffAnswer = try await post(
            "sync/v1/phone-move/handoff",
            PhoneMoveHandoffRequest(moveId: offer.moveId, code: offer.code, publicKey: oneTime.publicKey.rawRepresentation))
        let pin = server.pin
        return try KeyHandoff.open(
            HPKESealed(encapsulatedKey: handed.enc, ciphertext: handed.ciphertext),
            oneTimeKey: oneTime,
            context: KeyHandoffContext(
                userId: pin.userId, moveId: offer.moveId, oldCounter: pin.counter, oldManifestHash: pin.manifestHash),
            pinnedIdentityKey: pin.identityKey,
            currentGroups: try SignedManifest(parsing: server.signed).manifest.groups)
    }

    /// Whether the server names `signed` as the account's newest manifest for this phone. 404: not (yet).
    private func isServerHead(_ signed: Data) async throws -> Bool {
        let data: Data
        do {
            data = try await device.send("sync/v1/phone-move/head", method: "GET", body: nil)
        } catch APIError.status(404) {
            return false
        }
        let head = try JSONDecoder().decode(PhoneManifestReceiptAnswer.self, from: data)
        return head.hash.map { ConstantTime.equals($0, Data(SHA256.hash(data: signed))) } ?? false
    }

    private func post<Body: Encodable, Answer: Decodable>(_ path: String, _ body: Body) async throws -> Answer {
        let answer = try await device.send(path, method: "POST", body: try JSONEncoder().encode(body))
        return try JSONDecoder().decode(Answer.self, from: answer)
    }
}
