import CryptoKit
import Foundation

/// The recovering phone's side of a recovery (docs/phone-keys.md, recovery), for the screens to drive. The app is the
/// account's recovery device (`DeviceEnroller.enrollRecovery`). `prepare` fetches the recovery seal, opens it with the
/// code from the kit, checks the manifest as at first use and opens that epoch's keys, then makes the change 4 with new
/// keys and a new recovery code, and has the old identity key sign its part. `request` takes the owner's typed groups of
/// the new code, signs the change 4 on the account's slot (based on the opened manifest), stores RK and sends the change 4
/// with a proof that this phone holds the old code: the code itself never leaves the phone. The server carries it out
/// after 24 hours unless it is cancelled; `settle` then confirms it here.
public struct PhoneRecoveryFlow: Sendable {
    static let path = "sync/v1/recovery"
    let device: any DeviceRequesting

    public init(device: any DeviceRequesting) {
        self.device = device
    }

    /// `minKeyEpoch` and `minCounter` are the two numbers of the kit, never the server's: the manifest must be at least that
    /// new. Without them (below 1) the recovery is refused, as a server could otherwise serve an older manifest to sign on.
    /// Without `userId` the account is the one the seal's manifest names; the code opens the seal only under that account.
    public func prepare(
        code: RecoveryCode, userId: UUID? = nil, phoneId: UUID, minKeyEpoch: Int64, minCounter: Int64, now: Date = Date()
    ) async throws -> PhoneRecoveryPrepared {
        guard minKeyEpoch >= 1, minCounter >= 1 else {
            throw PhoneRecoveryRefusal.kitNumbersMissing
        }
        let answer = try await sealAnswer()
        let userId = try userId ?? SignedPhoneManifest(parsing: answer.manifest).manifest.userId
        let opened = try RecoveryOpening.open(
            answer, code: code, userId: userId, minKeyEpoch: minKeyEpoch, minCounter: minCounter, now: now)
        let plan = try PhoneMovePlan.recovering(
            userId: userId, phoneId: phoneId, oldSigned: opened.signed, handoff: opened.keys)
        return PhoneRecoveryPrepared(
            oldSigned: opened.signed, oldPin: opened.pin, recoveryId: opened.recoveryId, plan: plan, keyChange: try KeyChangeSigner.signedAhead(plan.manifest, by: opened.keys.identity),
            code: code)
    }

    /// Signs and sends the change 4 once the owner typed back the asked groups of the new code (numbered 1 to 8): the
    /// account's slot in `slotFolder`, and RK sealed to the Secure Enclave key there. Returns when the server carries it
    /// out. Signing again after a failed send gives the same bytes, and the server answers the same request the same.
    public func request(
        _ prepared: PhoneRecoveryPrepared, typed: [Int: String], slotFolder: URL, protectedDataAvailable: Bool,
        timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws -> Date? {
        let store = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        try Self.startSlot(prepared, in: store)
        return try await request(
            prepared, typed: typed, slots: store, keyStore: try .secureEnclave(folder: slotFolder),
            clock: SigningClock(now: Date(), server: nil, confirmation: timeConfirmation))
    }

    /// The account the recovery seal's manifest names; the code checks it later, when it opens that seal.
    public func accountId() async throws -> UUID {
        try SignedPhoneManifest(parsing: try await sealAnswer().manifest).manifest.userId
    }

    /// Withdraws this phone's waiting request and sets its change 4 aside, so the next attempt starts again. False when no
    /// request waited on the server; when that is because it was carried out meanwhile, the change stays and is confirmed.
    public func cancel(phoneId: UUID, slotFolder: URL, protectedDataAvailable: Bool) async throws -> Bool {
        let store = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        let userId = try SignedPhoneManifest(parsing: try await sealAnswer().manifest).manifest.userId
        return try await cancel(userId, phoneId: phoneId, in: store, now: Date())
    }

    /// Where this phone's recovery stands, after a restart too: `done` once the server carried it out (and the slot confirmed
    /// it), `waiting` while a signed change 4 waits for that, `enterKit` otherwise.
    func stage(_ userId: UUID, phoneId: UUID, in store: FilePhoneManifestSlots, now: Date) async throws -> PhoneRecoveryStage {
        if try await settle(userId, phoneId: phoneId, in: store, now: now) {
            return .done
        }
        guard FileManager.default.fileExists(atPath: store.file(userId).path) else {
            return .enterKit
        }
        return try store.update(userId) { $0.unconfirmed.isEmpty } ? .enterKit : .waiting
    }

    func cancel(_ userId: UUID, phoneId: UUID, in store: FilePhoneManifestSlots, now: Date) async throws -> Bool {
        let withdrawn: Bool
        do {
            _ = try await send("DELETE", nil)
            withdrawn = true
        } catch APIError.status(404) {
            // Nothing waits: cancelled elsewhere, or carried out just now. Then the change 4 is the account's manifest and
            // its keys are on this phone only.
            if try await settle(userId, phoneId: phoneId, in: store, now: now) {
                return false
            }
            withdrawn = false
        }
        if FileManager.default.fileExists(atPath: store.file(userId).path) {
            try store.update(userId) { slot in
                slot = PhoneManifestSlot(base: slot.base)
            }
        }
        return withdrawn
    }

    /// After the 24 hours: true once the server names this phone's change 4 as the account's manifest for it, and the
    /// slot confirmed it. False until the server carried it out: while it waits, and when it was cancelled or overtaken
    /// (the server names another manifest, or none for this phone).
    public func settle(userId: UUID, phoneId: UUID, slotFolder: URL, protectedDataAvailable: Bool) async throws -> Bool {
        let store = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        return try await settle(userId, phoneId: phoneId, in: store, now: Date())
    }

    func request(
        _ prepared: PhoneRecoveryPrepared, typed: [Int: String], slots: any PhoneManifestSlots, keyStore: PhoneRootKeyStore,
        clock: SigningClock
    ) async throws -> Date? {
        guard prepared.confirms(typed) else {
            throw PhoneRecoveryRefusal.newCodeNotConfirmed
        }
        let plan = prepared.plan
        let signed = try PhoneManifestSigner.sign(
            plan.manifest, identityKey: plan.keys.identity, keyChange: prepared.keyChange, slots: slots, clock: clock)
        try keyStore.store(plan)
        var code = prepared.code.key.withUnsafeBytes { Data($0) }
        defer {
            code.resetBytes(in: 0..<code.count)
        }
        let body = PhoneRecoveryRequest(
            manifest: signed,
            proof: try RecoveryVerifier.proof(
                code: code, userId: plan.userId, recoveryId: prepared.recoveryId, manifest: signed),
            seals: plan.seals, recovery: plan.recovery)
        let answer = try await send("POST", try JSONEncoder().encode(body))
        return try JSONDecoder().decode(PhoneRecoveryWaiting.self, from: answer).due
    }

    func settle(_ userId: UUID, phoneId: UUID, in store: FilePhoneManifestSlots, now: Date) async throws -> Bool {
        guard FileManager.default.fileExists(atPath: store.file(userId).path) else {
            return false
        }
        // Done once the slot's confirmed manifest names this phone: the opened one named the lost phone.
        let (done, waiting) = try store.update(userId) { slot -> (Bool, Data?) in
            guard case .confirmed(let pin) = slot.base else {
                return (false, nil)
            }
            return (slot.unconfirmed.isEmpty && pin.phone.phoneId == phoneId, slot.unconfirmed.last)
        }
        guard !done else {
            return true
        }
        // A recovery's change 4, or a move between phones' change 3.
        guard let waiting, try [.rotationForCause, .rotation].contains(SignedPhoneManifest(parsing: waiting).manifest.change),
              try await isHead(waiting)
        else {
            return false
        }
        try PhoneManifestSigner.confirm(waiting, userId: userId, slots: store, now: now)
        return true
    }

    /// The account's slot for this recovery, based on the opened manifest. A slot an earlier attempt left on another base
    /// starts again: the server never carried that one out.
    static func startSlot(_ prepared: PhoneRecoveryPrepared, in store: FilePhoneManifestSlots) throws {
        let base = PhoneManifestBase.confirmed(prepared.oldPin)
        let userId = prepared.plan.userId
        do {
            try store.create(userId, base: base)
            return
        } catch PhoneManifestSigningError.slotExists {
            // Handled below.
        }
        try store.update(userId) { slot in
            let identity = prepared.plan.manifest.identityKey
            let ours = try slot.unconfirmed.allSatisfy { try SignedPhoneManifest(parsing: $0).manifest.identityKey == identity }
            if slot.base != base || !ours {
                slot = PhoneManifestSlot(base: base)
            }
        }
    }

    /// Whether the server names `signed` as the account's newest manifest for this phone; 403 or 404 while it is not.
    private func isHead(_ signed: Data) async throws -> Bool {
        let data: Data
        do {
            data = try await device.send("sync/v1/phone-move/head", method: "GET", body: nil)
        } catch APIError.status(404), APIError.status(403) {
            return false
        }
        let head = try JSONDecoder().decode(PhoneManifestReceiptAnswer.self, from: data)
        return head.hash.map { ConstantTime.equals($0, Data(SHA256.hash(data: signed))) } ?? false
    }

    private func sealAnswer() async throws -> RecoverySealAnswer {
        try JSONDecoder().decode(RecoverySealAnswer.self, from: try await send("GET", nil))
    }

    private func send(_ method: String, _ body: Data?) async throws -> Data {
        do {
            return try await device.send(Self.path, method: method, body: body)
        } catch DeviceSessionError.conflict, APIError.status(409) {
            throw PhoneRecoveryRefusal.refused
        } catch APIError.status(403) {
            throw PhoneRecoveryRefusal.notRecoveryDevice
        }
    }
}
