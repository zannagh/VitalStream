import Foundation

extension PairingStore {
    /// The server says it no longer knows this phone (it was unpaired there, while a reset waited, say). There is
    /// nothing left to tell it: the pairing is deleted here and the person starts again.
    ///
    /// With `slotFolder`, the phone keys this phone held are retired first (`PhoneKeyRetirement`): its slot archived,
    /// and the keys deleted when this phone handed them over itself.
    public func serverUnpairedThisPhone(slotFolder: URL? = nil, protectedDataAvailable: Bool = false) {
        guard case .paired(let record) = state else {
            return
        }
        if let slotFolder {
            retirePhoneKeys(of: record, in: slotFolder, protectedDataAvailable: protectedDataAvailable)
            listSetAside(folder: slotFolder) { try parking(slotFolder, protectedDataAvailable) }
        }
        guard (try? credentials.wipe()) != nil else {
            notice = PairingTexts.serverUnpairedNotDeleted
            return
        }
        startNewStep()
        show(.enterServer, notice: PairingTexts.serverUnpaired)
    }

    // Best effort: a slot or key that cannot be opened is left as it is.
    private func retirePhoneKeys(of record: PairingRecord, in folder: URL, protectedDataAvailable: Bool) {
        guard let userId = try? ManifestGate(store: credentials).pinnedUserId(for: record),
              let slots = try? FilePhoneManifestSlots.onThisPhone(folder: folder, protectedDataAvailable: protectedDataAvailable),
              let keyStore = try? PhoneRootKeyStore.secureEnclave(folder: folder)
        else {
            return
        }
        try? PhoneKeyRetirement.retire(userId, slots: slots, keyStore: keyStore, folder: folder)
    }
}
