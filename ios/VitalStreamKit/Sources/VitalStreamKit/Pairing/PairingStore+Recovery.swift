import Foundation

extension PairingStore {
    /// For an owner whose phone with the keys is lost: right after the passkey sign-in (at most ten minutes old), this app
    /// becomes the account's recovery device. The server tells the web and the old phone (`RecoveryDeviceAdded`).
    public func becomeRecoveryDevice() async {
        guard case .passphrase = state, !isWorking, let login else {
            return
        }
        let started = begin()
        let record: PairingRecord
        do {
            record = try await login.addRecoveryDevice(store: credentials, as: device, now: now())
        } catch {
            if started == step {
                notice = (error as? LoginError)?.message ?? PairingTexts.recoveryDeviceFailed
                isWorking = false
            }
            return
        }
        guard started == step else {
            // The person left meanwhile: what this answer stored on the phone is not wanted. The server ends the recovery
            // device on its own after a week, or the owner removes it on the web.
            forgetRecoveryDevice(record)
            await login.end()
            return
        }
        await login.end()
        self.login = nil
        state = .recovering(record)
        isWorking = false
    }

    // Wipes the stored pairing only while it is still this recovery device's, never one stored after it.
    private func forgetRecoveryDevice(_ record: PairingRecord) {
        guard let data = try? credentials.read(.pairing),
              let stored = try? JSONDecoder().decode(PairingRecord.self, from: data),
              stored.deviceId == record.deviceId, stored.isRecoveryDevice
        else {
            return
        }
        try? credentials.wipe()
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
