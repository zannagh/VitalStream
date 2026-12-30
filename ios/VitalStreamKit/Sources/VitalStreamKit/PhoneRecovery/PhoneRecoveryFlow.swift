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
    func request(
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

    /// The account the recovery QR named; only a pairing of an earlier version, which kept none, takes the server's word.
    func account(of record: PairingRecord) async throws -> UUID {
        if let account = record.accountId {
            return account
        }
        return try await accountId()
    }

    /// Withdraws this phone's waiting request and archives its change 4, so the next attempt starts again. Only the server's
    /// word that it withdrew it does that, given for the account this phone recovers.
    func cancel(_ record: PairingRecord, in store: FilePhoneManifestSlots, now: Date) async throws -> RecoveryCancel {
        let named = try await accountId()
        guard (record.accountId ?? named) == named else {
            throw PhoneRecoveryRefusal.notTheAccountsSeal
        }
        return try await cancel(named, phoneId: record.deviceId, in: store, now: now)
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

    func cancel(_ userId: UUID, phoneId: UUID, in store: FilePhoneManifestSlots, now: Date) async throws -> RecoveryCancel {
        do {
            _ = try await send("DELETE", nil)
        } catch APIError.status(404) {
            // Cancelled elsewhere, carried out just now, or a server that forgot: its keys may be on this phone only.
            return try await settle(userId, phoneId: phoneId, in: store, now: now) ? .carriedOut : .notWaiting
        }
        if FileManager.default.fileExists(atPath: store.file(userId).path) {
            // Archived first: the server also answers so where it cannot rule out that it carried the change out.
            try store.dropWaiting(userId)
        }
        return .withdrawn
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
        let encoded = try JSONEncoder().encode(body)
        do {
            return try JSONDecoder().decode(PhoneRecoveryWaiting.self, from: try await send("POST", encoded)).due
        } catch {
            throw PhoneSendFailure.after(error)
        }
    }

    /// After the 24 hours: true once the server names this phone's change 4 as the account's manifest for it, and the
    /// slot confirmed it. False until the server carried it out: while it waits, and when it was cancelled or overtaken
    /// (the server names another manifest, or none for this phone).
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
        let archived = try ArchivedChange.all(userId, phoneId: phoneId, in: store)
        guard waiting != nil || !archived.isEmpty, let head = try await headHash() else {
            return false
        }
        // A recovery's change 4, or a move between phones' change 3.
        if let waiting, Self.isHead(waiting, head),
           try [.rotationForCause, .rotation].contains(SignedPhoneManifest(parsing: waiting).manifest.change) {
            try PhoneManifestSigner.confirm(waiting, userId: userId, slots: store, now: now)
            return true
        }
        // One that was cancelled or replaced here, and that the server carried out after all.
        guard let taken = archived.first(where: { Self.isHead($0.signed, head) }), try taken.activate(in: store) else {
            return false
        }
        try PhoneManifestSigner.confirm(taken.signed, userId: userId, slots: store, now: now)
        return true
    }

    /// The account's slot for this recovery, based on the opened manifest. A slot an earlier attempt left on another base,
    /// or with other keys, is archived and a new one takes its place.
    static func startSlot(_ prepared: PhoneRecoveryPrepared, in store: FilePhoneManifestSlots) throws {
        let base = PhoneManifestBase.confirmed(prepared.oldPin)
        let identity = prepared.plan.manifest.identityKey
        try store.start(prepared.plan.userId, base: base) { slot in
            try slot.base == base && slot.unconfirmed.allSatisfy {
                try SignedPhoneManifest(parsing: $0).manifest.identityKey == identity
            }
        }
    }

    private static func isHead(_ signed: Data, _ head: Data) -> Bool {
        ConstantTime.equals(head, Data(SHA256.hash(data: signed)))
    }

    /// The hash of the account's newest manifest, if the server names one for this phone; 403 or 404 while it does not.
    private func headHash() async throws -> Data? {
        let data: Data
        do {
            data = try await device.send("sync/v1/phone-move/head", method: "GET", body: nil)
        } catch APIError.status(404), APIError.status(403) {
            return nil
        }
        return try JSONDecoder().decode(PhoneManifestReceiptAnswer.self, from: data).hash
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
