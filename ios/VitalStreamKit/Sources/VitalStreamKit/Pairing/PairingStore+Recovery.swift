import Foundation

extension PairingStore {
    /// The person lost the phone that holds the account's keys: after the passkey sign-in (at most ten minutes old), this
    /// app becomes the account's recovery device. The web and the old phone are told (`RecoveryDeviceAdded`).
    public func becomeRecoveryDevice() async {
        guard case .passphrase = state, !isWorking, let login else {
            return
        }
        let started = begin()
        do {
            let record = try await login.addRecoveryDevice(store: credentials, as: device, now: now())
            guard started == generation else {
                return
            }
            await login.end()
            self.login = nil
            state = .recovering(record)
        } catch {
            guard started == generation else {
                return
            }
            notice = (error as? LoginError)?.message ?? "This iPhone could not be made the recovery device. Try again."
        }
        isWorking = false
    }

    /// The flow the recovery screens drive.
    public func phoneRecoveryFlow() -> PhoneRecoveryFlow {
        PhoneRecoveryFlow(device: deviceSession)
    }

    /// Forgets this recovery device here (after a cancel, or when the server no longer knows it). The server ends it
    /// itself a week after it was added, or the owner removes it on the web.
    public func endRecovery(notice text: String? = nil) {
        guard case .recovering = state else {
            return
        }
        try? credentials.wipe()
        notice = text
        state = .enterServer
    }
}
