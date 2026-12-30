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

    /// Opens the kit for a recovery (`PhoneRecoveryFlow.prepare`).
    public func prepareRecovery(code: RecoveryCode, minKeyEpoch: Int64, minCounter: Int64) async throws -> PhoneRecoveryPrepared {
        try await prepareRecovery(code: code, minKeyEpoch: minKeyEpoch, minCounter: minCounter, flow: phoneRecoveryFlow())
    }

    func prepareRecovery(
        code: RecoveryCode, minKeyEpoch: Int64, minCounter: Int64, flow: PhoneRecoveryFlow
    ) async throws -> PhoneRecoveryPrepared {
        try await inRecovery { record in
            try await flow.prepare(
                code: code, userId: record.accountId, phoneId: record.deviceId, minKeyEpoch: minKeyEpoch, minCounter: minCounter,
                now: now())
        }
    }

    /// Opens the kit for a takeover (`PhoneHandoffTakeover.prepare`).
    public func prepareHandoff(
        _ takeover: PhoneHandoffTakeover, code: RecoveryCode, minKeyEpoch: Int64, minCounter: Int64
    ) async throws -> PhoneHandoffPrepared {
        try await inRecovery { _ in
            try await takeover.prepare(code: code, minKeyEpoch: minKeyEpoch, minCounter: minCounter, now: now())
        }
    }

    /// A change of keys may have reached the server, though no answer came. Both kits must be kept then, and leaving sets the
    /// recovery aside. It stays so until the server answers a send or a cancel.
    public var mayHaveSent: Bool {
        guard case .recovering(let record) = state else {
            return false
        }
        return unansweredSend == record.deviceId
    }

    /// The last send failed, whether or not it arrived: the page with the opened kit then offers to leave.
    public var hasFailedSend: Bool {
        guard case .recovering(let record) = state else {
            return false
        }
        return failedSend == record.deviceId
    }

    /// Runs a step that sends a change of keys. Once one send got no answer, the failure of a later one does not prove that
    /// nothing arrived: it throws `PhoneSendFailure.mayHaveArrived` too. The questions to the owner before a send pass.
    func sendingInRecovery<Result>(_ step: @MainActor () async throws -> Result) async throws -> Result {
        guard case .recovering(let record) = state else {
            throw PhoneRecoveryRefusal.notRecoveryDevice
        }
        do {
            let result = try await inRecovery { _ in
                recoveryMemory.setAccepted(nil)
                return try await step()
            }
            recoveryMemory.setAccepted(record.deviceId)
            unansweredSend = nil
            failedSend = nil
            return result
        } catch {
            switch error {
            case PhoneManifestSigningError.askOwner, PhoneRecoveryRefusal.newCodeNotConfirmed:
                throw error
            case PhoneSendFailure.mayHaveArrived:
                unansweredSend = record.deviceId
                failedSend = record.deviceId
                throw error
            default:
                failedSend = record.deviceId
                throw unansweredSend == record.deviceId ? PhoneSendFailure.mayHaveArrived : error
            }
        }
    }

    /// Signs and sends the recovery (`PhoneRecoveryFlow.request`).
    public func requestRecovery(
        _ prepared: PhoneRecoveryPrepared, typed: [Int: String], slotFolder: URL, protectedDataAvailable: Bool,
        timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws -> Date? {
        try await sendingInRecovery {
            try await phoneRecoveryFlow().request(
                prepared, typed: typed, slotFolder: slotFolder, protectedDataAvailable: protectedDataAvailable,
                timeConfirmation: timeConfirmation)
        }
    }

    /// The takeover from an old iPhone that still works, for the account this iPhone recovers.
    public func startHandoff() async throws -> PhoneHandoffTakeover {
        try await inRecovery { record in
            let account = try await phoneRecoveryFlow().account(of: record)
            return phoneHandoffTakeover(
                session: PhoneHandoffSession(server: record.server.origin, accountId: account, deviceId: record.deviceId))
        }
    }

    /// Signs and sends the takeover (`PhoneHandoffTakeover.finish`).
    public func finishHandoff(
        _ takeover: PhoneHandoffTakeover, _ prepared: PhoneHandoffPrepared, typed: [Int: String], slotFolder: URL,
        protectedDataAvailable: Bool, timeConfirmation: OwnerTimeConfirmation? = nil
    ) async throws {
        try await sendingInRecovery {
            try await takeover.finish(
                prepared, typed: typed, slotFolder: slotFolder, protectedDataAvailable: protectedDataAvailable,
                timeConfirmation: timeConfirmation)
        }
    }

    /// Withdraws the sent recovery (`PhoneRecoveryFlow.cancel`).
    public func cancelRecovery(slotFolder: URL, protectedDataAvailable: Bool) async throws -> RecoveryCancel {
        try await inRecovery { record in
            let slots = try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
            let cancelled = try await phoneRecoveryFlow().cancel(record, in: slots, now: now())
            if cancelled == .withdrawn {
                unansweredSend = nil
            }
            return cancelled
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
            do {
                return try await step(record)
            } catch DeviceSessionError.unpaired {
                recoveryMemory.answered(record.deviceId, at: now(), refused: true)
                throw DeviceSessionError.unpaired
            }
        }
    }

    /// When the server last answered this recovery device, whatever it said.
    public var recoveryLastAnswer: Date? {
        guard case .recovering(let record) = state else {
            return nil
        }
        return recoveryMemory.lastAnswer(record.deviceId)
    }

    /// Asks every few seconds whether the old iPhone handed its key over. False once the server refuses this iPhone (401):
    /// then nothing asks again without a tap. A server that does not answer is asked again.
    public func waitForHandoff(_ takeover: PhoneHandoffTakeover, pause: @MainActor () async throws -> Void) async throws -> Bool {
        while case .recovering(let record) = state {
            do {
                if try await takeover.isHandedOver() {
                    return true
                }
            } catch DeviceSessionError.unpaired {
                recoveryMemory.answered(record.deviceId, at: now(), refused: true)
                return false
            } catch {
                // No answer now: asked again after the pause.
            }
            try await pause()
        }
        return false
    }

    /// Where the recovery stands, for the recovery screen; finishes it (`finishRecovery`) when this phone holds the keys.
    /// The slot is asked before the server, so a phone whose takeover is confirmed here is paired without a connection.
    /// `onTap`: the owner asked for it. After a 401 the server is asked only then.
    public func lookAtRecovery(slotFolder: URL, protectedDataAvailable: Bool, onTap: Bool) async -> RecoveryLook {
        await lookAtRecovery(flow: phoneRecoveryFlow(), onTap: onTap) {
            try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        }
    }

    func lookAtRecovery(
        flow: PhoneRecoveryFlow, onTap: Bool = true, slots: () throws -> FilePhoneManifestSlots
    ) async -> RecoveryLook {
        await recoveryTurns.run {
            guard case .recovering(let record) = state else {
                return .left
            }
            guard onTap || !recoveryMemory.isRefused(record.deviceId) else {
                return .obstacle(RecoveryObstacle(DeviceSessionError.unpaired, record: record, now: now()))
            }
            return await look(record, flow: flow, slots: slots)
        }
    }

    private func look(
        _ record: PairingRecord, flow: PhoneRecoveryFlow, slots: () throws -> FilePhoneManifestSlots
    ) async -> RecoveryLook {
        do {
            let slots = try slots()
            try await finishRecovery(flow: flow, slots: slots)
            guard state == .recovering(record) else {
                return .left
            }
            // Asks the server, so a recovery device it no longer knows is found here.
            let named = try await flow.accountId()
            recoveryMemory.answered(record.deviceId, at: now(), refused: false)
            // The account the QR named is looked at, whatever the server answers.
            let account = record.accountId ?? named
            guard account == named else {
                return .tryAgain(PairingTexts.recoveryOtherAccount)
            }
            switch try await flow.stage(account, phoneId: record.deviceId, in: slots, now: now()) {
            case .enterKit: return .enterKit
            case .waiting: return recoveryMemory.isAccepted(record.deviceId) ? .waiting : .sentWithoutAnswer
            case .done: return .tryAgain(PairingTexts.recoveryNotConfirmed)
            }
        } catch is CredentialStoreError, is PhoneManifestSigningError {
            return .tryAgain(PairingTexts.recoveryStoreUnavailable)
        } catch {
            // Nothing ends here, also not after a 401: this phone may hold the account's only keys.
            let obstacle = RecoveryObstacle(error, record: record, now: now())
            if obstacle.isAnswer {
                recoveryMemory.answered(record.deviceId, at: now(), refused: error as? DeviceSessionError == .unpaired)
            }
            return .obstacle(obstacle)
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
}
