import Foundation

extension PairingStore {
    /// The person answered "Is this your server?" for a recovery QR with yes: this app becomes the account's recovery
    /// device (the server tells the web and the old phone, `RecoveryDeviceAdded`). The recovery screen follows, where the
    /// owner recovers the keys with the kit, or takes them over from the old iPhone.
    public func confirmRecovery() async {
        guard case .confirmRecovery(let proposal) = state, !isWorking else {
            return
        }
        notice = nil
        isWorking = true
        state = .enrollingRecovery(proposal)
        defer { isWorking = false }
        do {
            let enroller = DeviceEnroller(store: credentials, session: session, now: now)
            state = .recovering(try await enroller.enrollRecovery(proposal.offer, as: device))
            mayBeEnrolled = false
        } catch {
            settle(PairingTexts.recoveryEnrollment(error), back: .confirmRecovery(proposal))
        }
    }

    /// The flow behind the recovery screens. What changes something goes through this store instead (`requestRecovery`,
    /// `finishHandoff`, `cancelRecovery`), one step at a time.
    public func phoneRecoveryFlow() -> PhoneRecoveryFlow {
        PhoneRecoveryFlow(device: deviceSession)
    }

    /// Signs and sends the recovery (`PhoneRecoveryFlow.request`).
    public func requestRecovery(
        _ prepared: PhoneRecoveryPrepared, typed: [Int: String], slotFolder: URL, protectedDataAvailable: Bool,
        timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws -> Date? {
        try await inRecovery { _ in
            try await phoneRecoveryFlow().request(
                prepared, typed: typed, slotFolder: slotFolder, protectedDataAvailable: protectedDataAvailable,
                timeConfirmation: timeConfirmation)
        }
    }

    /// The takeover from an old iPhone that still works, for the account this iPhone recovers.
    public func startHandoff() async throws -> PhoneHandoffTakeover {
        guard case .recovering(let record) = state else {
            throw PhoneRecoveryRefusal.notRecoveryDevice
        }
        let account = try await phoneRecoveryFlow().account(of: record)
        return phoneHandoffTakeover(
            session: PhoneHandoffSession(server: record.server.origin, accountId: account, deviceId: record.deviceId))
    }

    /// Signs and sends the takeover (`PhoneHandoffTakeover.finish`).
    public func finishHandoff(
        _ takeover: PhoneHandoffTakeover, _ prepared: PhoneHandoffPrepared, typed: [Int: String], slotFolder: URL,
        protectedDataAvailable: Bool, timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        try await inRecovery { _ in
            try await takeover.finish(
                prepared, typed: typed, slotFolder: slotFolder, protectedDataAvailable: protectedDataAvailable,
                timeConfirmation: timeConfirmation)
        }
    }

    /// Withdraws the sent recovery (`PhoneRecoveryFlow.cancel`).
    public func cancelRecovery(slotFolder: URL, protectedDataAvailable: Bool) async throws -> RecoveryCancel {
        try await inRecovery { record in
            let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
            return try await phoneRecoveryFlow().cancel(record, in: slots, now: now())
        }
    }

    /// Runs a step in its turn, only while this app still is the recovery device: a step that waited behind the end of the
    /// recovery, or was cancelled meanwhile, sends nothing.
    func inRecovery<Result>(_ step: @MainActor (PairingRecord) async throws -> Result) async throws -> Result {
        try await recoveryTurns.run {
            try Task.checkCancellation()
            guard case .recovering(let record) = state else {
                throw PhoneRecoveryRefusal.notRecoveryDevice
            }
            return try await step(record)
        }
    }

    /// Where the recovery stands, for the recovery screen; finishes it (`finishRecovery`) when this phone holds the keys.
    /// The slot is asked before the server, so a phone whose takeover is confirmed here is paired without a connection.
    public func lookAtRecovery(slotFolder: URL, protectedDataAvailable: Bool) async -> RecoveryLook {
        await lookAtRecovery(flow: phoneRecoveryFlow()) {
            try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        }
    }

    func lookAtRecovery(flow: PhoneRecoveryFlow, slots: () throws -> FilePhoneManifestSlots) async -> RecoveryLook {
        await recoveryTurns.run { await look(flow: flow, slots: slots) }
    }

    private func look(flow: PhoneRecoveryFlow, slots: () throws -> FilePhoneManifestSlots) async -> RecoveryLook {
        guard case .recovering(let record) = state else {
            return .left
        }
        do {
            let slots = try slots()
            try await finishRecovery(flow: flow, slots: slots)
            guard state == .recovering(record) else {
                return .left
            }
            // Asks the server, so a recovery device it no longer knows is found here.
            let named = try await flow.accountId()
            // The account the QR named is looked at, whatever the server answers.
            let account = record.accountId ?? named
            guard account == named else {
                return .tryAgain(PairingTexts.recoveryOtherAccount)
            }
            switch try await flow.stage(account, phoneId: record.deviceId, in: slots, now: now()) {
            case .enterKit: return .enterKit
            case .waiting: return .waiting
            case .done: return .tryAgain(PairingTexts.recoveryNotConfirmed)
            }
        } catch DeviceSessionError.unpaired {
            endRecovery(notice: PairingTexts.recoveryDeviceUnknown)
            return .left
        } catch is CredentialStoreError, is PhoneManifestSigningError {
            return .tryAgain(PairingTexts.recoveryStoreUnavailable)
        } catch {
            return .tryAgain(PairingTexts.recoveryServerUnreachable)
        }
    }

    /// Once this recovery device holds the account's keys (recovered after the wait, or taken over from the old phone), it
    /// is an ordinary phone: the pairing is stored as one and the app syncs. Changes nothing before that. Asked whenever
    /// the recovery screen looks, so a phone an earlier version left as the recovery device is settled at its next launch.
    func finishRecovery(flow: PhoneRecoveryFlow, slots: FilePhoneManifestSlots) async throws {
        guard case .recovering(let record) = state,
              let paired = try await flow.pairing(after: record, in: slots, now: now()),
              // The person may have ended the recovery meanwhile: its pairing must not come back.
              state == .recovering(record)
        else {
            return
        }
        try credentials.save(try JSONEncoder().encode(paired), in: .pairing)
        show(.paired(paired), notice: PairingTexts.recoveryDone)
    }

    /// Forgets this recovery device on the phone once the server no longer knows it.
    private func endRecovery(notice text: String? = nil) {
        guard case .recovering = state else {
            return
        }
        try? credentials.wipe()
        show(.enterServer, notice: text)
    }
}
