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
