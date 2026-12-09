import Foundation

extension PairingStore {
    /// The server answered that it does not know this phone any more (it was unpaired there, for example while a
    /// reset was pending). Nothing is left to tell the server: the stored pairing goes and the person starts over.
    ///
    /// With `slotFolder`, the phone keys this phone held are retired first (`PhoneKeyRetirement`): the slot archived, and
    /// the keys deleted if this phone handed them over itself.
    public func serverUnpairedThisPhone(slotFolder: URL? = nil, protectedDataAvailable: Bool = false) {
        guard case .paired(let record) = state else {
            return
        }
        if let slotFolder, let userId = try? ManifestGate(store: credentials, device: deviceSession).pinnedUserId(for: record),
           let slots = try? FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable),
           let keyStore = try? PhoneRootKeyStore.secureEnclave(folder: slotFolder) {
            try? PhoneKeyRetirement.retire(userId, slots: slots, keyStore: keyStore, folder: slotFolder)
        }
        do {
            try credentials.wipe()
            notice = "The server unpaired this iPhone. Pair it again from the start."
        } catch {
            notice = "The server unpaired this iPhone, but its pairing could not be deleted here. Try unpairing again."
            return
        }
        generation += 1
        state = .enterServer
    }
}
