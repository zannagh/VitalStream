import Foundation

extension PairingStore {
    /// The server says it no longer knows this phone (it was unpaired there, while a reset waited, say). There is
    /// nothing left to tell it: the pairing is deleted here and the person starts again.
    ///
    /// The account's slot is archived first. Keys this phone handed over were deleted before this, when the
    /// answer came (`serverSignedOut`); nothing is deleted here, as the caller also comes with weaker signs than that answer.
    public func serverUnpairedThisPhone() {
        guard case .paired(let record) = state else {
            return
        }
        archiveSlot(of: record)
        guard (try? credentials.wipe()) != nil else {
            notice = PairingTexts.serverUnpairedNotDeleted
            return
        }
        startNewStep()
        show(.enterServer, notice: PairingTexts.serverUnpaired)
    }

    /// The one step for the server's answer that this phone is unpaired, whichever request got it (`DeviceSession`): keys this
    /// phone handed over are deleted (`PhoneKeyRetirement`). It changes nothing else: without the handover's marker, or with
    /// newer keys, a server that answers so by mistake costs nothing. Never during a recovery, which may hold the only keys,
    /// and never for a pairing that is no longer the stored one: that answer comes late, after the owner left.
    func serverSignedOut(_ record: PairingRecord) {
        guard let phoneKeys, !record.isRecoveryDevice, record.deviceId != leavingDevice,
              let stored = try? credentials.read(.pairing), (try? JSONDecoder().decode(PairingRecord.self, from: stored)) == record,
              let userId = (try? ManifestGate(store: credentials).pinnedUserId(for: record)) ?? record.accountId
        else {
            return
        }
        // What fails is due, also when the key store cannot be opened now, and the next launch goes on with it.
        try? PhoneKeyRetirement.deleteHandedOver(userId, folder: phoneKeys.folder) { try phoneKeys.slots().parked() }
        listSetAside(folder: phoneKeys.folder) {
            RecoveryParking(slots: try phoneKeys.slots(), credentials: credentials, session: deviceSession)
        }
    }
}
