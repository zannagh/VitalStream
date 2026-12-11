import Foundation

/// The phone's side of a new account's setup under phone keys (docs/phone-keys.md, setup steps 3 to 6), after the
/// enrolment with the setup QR. `prepare` asks the server for its signed "no manifest" and makes the keys: RK, the
/// identity key, the phone's own keys and a first key for every group (a genesis: no history, no handoff). `finish` takes
/// the owner's typed recovery groups, starts the account's slot, signs the genesis on it, stores RK, sends the genesis with
/// the seals and confirms it. The caller asks for Face ID before `prepare`; nothing is signed or sent before `finish`.
/// After a reset (phone and kit lost) this phone may still hold the account's old slot: the caller then asks for the
/// owner's "yes, this account was reset" instead and calls `startAgainAfterReset` right after `prepare`.
public struct PhoneSetupFlow: Sendable {
    private let device: any DeviceRequesting
    private let record: PairingRecord
    private let now: @Sendable () -> Date

    public init(device: any DeviceRequesting, record: PairingRecord, now: @escaping @Sendable () -> Date = { Date() }) {
        self.device = device
        self.record = record
        self.now = now
    }

    /// Throws `newAccountUnproven` when the server holds a manifest for the account, or its answer is not the signed "no
    /// manifest" of the queue-signing key pinned at the enrolment.
    public func prepare() async throws -> PhoneSetupPrepared {
        guard let userId = record.accountId else {
            throw PhoneManifestSigningError.newAccountUnproven
        }
        let challenge = NoServerManifest.challenge()
        let answer = try await device.send(PhoneSetupPaths.manifest(challenge: challenge), method: "GET", body: nil)
        let proof = try NoServerManifest(answer: answer, challenge: challenge, userId: userId, pairing: record, now: now())
        return PhoneSetupPrepared(proof: proof, plan: try PhoneMovePlan.genesis(userId: userId, phoneId: record.deviceId))
    }

    /// Signs and sends the genesis once the owner typed back the asked groups (numbered 1 to 8), on this phone: the
    /// account's slot in `slotFolder`, and RK sealed to its Secure Enclave key there. Signing again after a failed send
    /// gives the same bytes; a genesis of an earlier attempt with other keys, never stored, is set aside first. The first
    /// manifest always asks the owner for the date: it throws `askOwner(question)`; show the date, and on a yes call again
    /// with `question.answered(atMs:)`.
    public func finish(
        _ prepared: PhoneSetupPrepared, typed: [Int: String], slotFolder: URL, protectedDataAvailable: Bool,
        timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        let store = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        try Self.startSlot(prepared, in: store)
        try await finish(
            prepared, typed: typed, slots: store, keyStore: try .secureEnclave(folder: slotFolder),
            clock: SigningClock(now: now(), server: prepared.proof.serverTime, confirmation: timeConfirmation))
    }

    /// After the app stopped while its genesis waited (a lost reply, a restart): true when the account's slot on this
    /// phone is confirmed, now or before, and the server holds a manifest for the account; false when the setup has to
    /// make its keys again (also for a slot confirmed before a reset).
    public func settleUnfinished(slotFolder: URL, protectedDataAvailable: Bool) async throws -> Bool {
        guard let userId = record.accountId,
              FileManager.default.fileExists(atPath: slotFolder.appendingPathComponent(Self.slotName(userId)).path)
        else {
            return false
        }
        let store = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        return try await settle(userId, in: store)
    }

    /// Whether this phone holds a slot of the account from before a reset: one that is not a new account's, or one it
    /// cannot open. Setting it aside needs the owner's "yes" (`startAgainAfterReset`); a new account's slot that an
    /// earlier attempt left is started again by `finish` without it.
    public func holdsSlotFromBefore(slotFolder: URL, protectedDataAvailable: Bool) throws -> Bool {
        guard let userId = record.accountId,
              FileManager.default.fileExists(atPath: slotFolder.appendingPathComponent(Self.slotName(userId)).path)
        else {
            return false
        }
        let store = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        return try Self.isFromBefore(userId, in: store)
    }

    /// After a reset: sets the account's old slot aside (kept, never read again) and starts a new account's, with the
    /// server's signed "no manifest" that `prepare` checked and the owner's "yes" of at most 10 minutes ago.
    public func startAgainAfterReset(
        _ prepared: PhoneSetupPrepared, confirmed: OwnerResetConfirmation, slotFolder: URL, protectedDataAvailable: Bool
    ) throws {
        let store = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        try store.startAgainAfterReset(prepared.proof, confirmed: confirmed, nowMs: Int64(now().timeIntervalSince1970 * 1000))
    }

    static func isFromBefore(_ userId: UUID, in slots: any PhoneManifestSlots) throws -> Bool {
        do {
            return try slots.update(userId) { $0.base != .newAccount }
        } catch PhoneManifestSigningError.noSlot {
            return false
        } catch PhoneManifestSigningError.slotUnreadable, PhoneManifestSigningError.slotKeyLost {
            return true
        }
    }

    /// As the public `finish`, with the slot, the key store and the clock given. `slots` must hold the account's slot of
    /// a new account (`startSlot`).
    func finish(
        _ prepared: PhoneSetupPrepared, typed: [Int: String], slots: any PhoneManifestSlots, keyStore: PhoneRootKeyStore,
        clock: SigningClock
    ) async throws {
        guard prepared.confirms(typed) else {
            throw PhoneMoveRefusal.recoveryNotConfirmed
        }
        let plan = prepared.plan
        let signed = try PhoneManifestSigner.sign(
            plan.manifest, identityKey: plan.keys.identity, keyChange: nil, slots: slots, clock: clock)
        try keyStore.store(plan)
        do {
            let completion = PhoneSetupCompletion(manifest: signed, seals: plan.seals, recovery: plan.recovery)
            _ = try await device.send(PhoneSetupPaths.complete, method: "POST", body: try JSONEncoder().encode(completion))
        } catch {
            // The genesis may have been stored with its reply lost.
            guard try await isServerHead(signed) else {
                throw error
            }
        }
        try PhoneManifestSigner.confirm(signed, userId: plan.userId, slots: slots, now: clock.now)
    }

    /// Confirms the waiting genesis of `userId` if the server serves it as the account's manifest.
    func settle(_ userId: UUID, in slots: any PhoneManifestSlots) async throws -> Bool {
        let (done, waiting) = try slots.update(userId) { slot -> (Bool, Data?) in
            if case .confirmed = slot.base {
                return (true, nil)
            }
            return (false, slot.unconfirmed.first)
        }
        if done {
            // A slot confirmed before a reset: the server now answers "no manifest".
            return try await serverHead() != nil
        }
        guard let waiting, try await isServerHead(waiting) else {
            return false
        }
        try PhoneManifestSigner.confirm(waiting, userId: userId, slots: slots, now: now())
        return true
    }

    /// The account's slot for this setup: a new account's. A slot an earlier attempt left with another genesis starts
    /// again: the server just said it holds no manifest, so that genesis never took effect. A confirmed slot is never
    /// touched.
    static func startSlot(_ prepared: PhoneSetupPrepared, in store: FilePhoneManifestSlots) throws {
        do {
            try store.createNewAccount(prepared.proof)
            return
        } catch PhoneManifestSigningError.slotExists {
            // Handled below.
        }
        try store.update(prepared.plan.userId) { slot in
            guard slot.base == .newAccount else {
                throw PhoneManifestSigningError.slotExists
            }
            let identity = prepared.plan.manifest.identityKey
            let ours = try slot.unconfirmed.allSatisfy { try SignedPhoneManifest(parsing: $0).manifest.identityKey == identity }
            if !ours {
                slot = PhoneManifestSlot(base: .newAccount)
            }
        }
    }

    /// Whether the server serves `signed` as the account's manifest.
    private func isServerHead(_ signed: Data) async throws -> Bool {
        try await serverHead().map { ConstantTime.equals($0, signed) } ?? false
    }

    /// The manifest the server serves for the account, or nil when it answers "no manifest".
    private func serverHead() async throws -> Data? {
        let path = PhoneSetupPaths.manifest(challenge: NoServerManifest.challenge())
        return try JSONDecoder().decode(
            PhoneSetupManifestAnswer.self, from: try await device.send(path, method: "GET", body: nil)).manifest
    }

    private static func slotName(_ userId: UUID) -> String {
        "\(userId.uuidString.lowercased()).slot"
    }
}
