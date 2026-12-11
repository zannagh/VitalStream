import Foundation

extension PairingStore {
    /// For an owner whose phone with the keys is lost: right after the sign-in (at most ten minutes old), this app
    /// becomes the account's recovery device. The server tells the web and the old phone (`RecoveryDeviceAdded`).
    /// `started` is the sign-in's step, which ends the work.
    func becomeRecoveryDevice(_ login: AccountLogin, started: UUID) async {
        let enrolment: RecoveryDeviceEnrolment
        do {
            enrolment = try await login.addRecoveryDevice(as: device, now: now())
        } catch {
            if started == step {
                notice = (error as? LoginError)?.message ?? PairingTexts.recoveryDeviceFailed
            }
            return
        }
        guard started == step else {
            // The person left meanwhile, and may have paired since: nothing of this answer is stored. The server ends the
            // recovery device on its own after a week, or the owner removes it on the web.
            await login.end()
            return
        }
        do {
            try enrolment.store(in: credentials)
        } catch {
            notice = PairingTexts.recoveryDeviceFailed
            return
        }
        await login.end()
        self.login = nil
        state = .recovering(enrolment.record)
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
