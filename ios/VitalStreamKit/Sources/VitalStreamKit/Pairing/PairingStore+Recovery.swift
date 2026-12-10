import Foundation

extension PairingStore {
    /// For an owner whose phone with the keys is lost: right after the passkey sign-in (at most ten minutes old), this app
    /// becomes the account's recovery device. The server tells the web and the old phone (`RecoveryDeviceAdded`).
    public func becomeRecoveryDevice() async {
        guard case .passphrase = state, !isWorking, let login else {
            return
        }
        let started = begin()
        let enrolment: RecoveryDeviceEnrolment
        do {
            enrolment = try await login.addRecoveryDevice(as: device, now: now())
        } catch {
            if started == step {
                notice = (error as? LoginError)?.message ?? PairingTexts.recoveryDeviceFailed
                isWorking = false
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
            isWorking = false
            return
        }
        await login.end()
        self.login = nil
        state = .recovering(enrolment.record)
        isWorking = false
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
