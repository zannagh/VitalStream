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

    /// Once this recovery device holds the account's keys (recovered after the wait, or taken over from the old phone), it
    /// is an ordinary phone: the pairing is stored as one and the app syncs. Changes nothing before that. Asked whenever
    /// the recovery screen looks, so a phone an earlier version left as the recovery device is settled at its next launch.
    public func finishRecovery(slotFolder: URL, protectedDataAvailable: Bool) async throws {
        try await finishRecovery(
            flow: phoneRecoveryFlow(),
            slots: try FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable))
    }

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
