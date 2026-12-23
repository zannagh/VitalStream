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

    /// The flow behind the recovery screens.
    public func phoneRecoveryFlow() -> PhoneRecoveryFlow {
        PhoneRecoveryFlow(device: deviceSession)
    }

    /// Where the recovery stands, for the recovery screen; finishes it (`finishRecovery`) when this phone holds the keys.
    /// The slot is asked before the server, so a phone whose takeover is confirmed here is paired without a connection.
    public func lookAtRecovery(slotFolder: URL, protectedDataAvailable: Bool) async -> RecoveryLook {
        await lookAtRecovery(flow: phoneRecoveryFlow()) {
            try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
        }
    }

    func lookAtRecovery(flow: PhoneRecoveryFlow, slots: () throws -> FilePhoneManifestSlots) async -> RecoveryLook {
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
            let account = try await flow.accountId()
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

    /// Forgets this recovery device on the phone (after a cancel, or when the server no longer knows it). The server
    /// ends it on its own a week after it was added, or when the owner removes it on the web.
    public func endRecovery(notice text: String? = nil) {
        guard case .recovering = state else {
            return
        }
        try? credentials.wipe()
        show(.enterServer, notice: text)
    }
}
