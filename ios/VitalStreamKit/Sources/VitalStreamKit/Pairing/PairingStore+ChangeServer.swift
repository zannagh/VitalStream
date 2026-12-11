import Foundation

extension PairingStore {
    /// Pairing with another server starts from scratch. After the owner authenticates, the phone asks the old server to
    /// unpair it, archives the old account's phone-key slot in `slotFolder` (kept, never deleted: the keys and the kit
    /// belong to that account, and recovering it later stays possible), deletes its key, secrets, pins and caches, and
    /// goes back to the first screen.
    public func changeServer(slotFolder: URL? = nil, protectedDataAvailable: Bool = false) async {
        await changeServer { record in
            guard let slotFolder,
                  let slots = try? FilePhoneManifestSlots.onThisPhone(folder: slotFolder, protectedDataAvailable: protectedDataAvailable)
            else {
                return
            }
            archiveSlot(of: record, in: slots)
        }
    }

    func changeServer(archiving archive: (PairingRecord) -> Void) async {
        guard case .paired(let record) = state, !isWorking else {
            return
        }
        isWorking = true
        notice = nil
        defer { isWorking = false }
        guard await owner.authenticate(reason: PairingTexts.ownerReason) else {
            return
        }
        let warning: String?
        switch await unpairFromServer() {
        case .refused:
            notice = PairingTexts.unpairRefused
            return
        case .done:
            warning = nil
        case .notTold:
            warning = PairingTexts.oldServerNotTold
        }
        archive(record)
        guard (try? credentials.wipe()) != nil else {
            notice = PairingTexts.notDeleted
            return
        }
        startNewStep()
        show(.enterServer, notice: warning)
    }

    /// Best effort, as when the server unpairs the phone: a missing slot (an account without phone keys) is fine, and
    /// one that cannot be set aside stays where it is, for the same account.
    func archiveSlot(of record: PairingRecord, in slots: FilePhoneManifestSlots) {
        guard let userId = try? ManifestGate(store: credentials, device: deviceSession).pinnedUserId(for: record) else {
            return
        }
        try? slots.archive(userId, nowMs: Int64(now().timeIntervalSince1970 * 1000))
    }

    private enum Unpairing {
        /// The server unpaired the phone, or did not know it any more.
        case done
        /// The server keeps the phone (409): it may be the last one that can cancel a pending reset.
        case refused
        /// The server could not be reached or answered something else; the phone is unpaired here all the same.
        case notTold
    }

    private func unpairFromServer() async -> Unpairing {
        do {
            try await deviceSession.send("sync/v1/device", method: "DELETE")
            return .done
        } catch DeviceSessionError.unpaired, DeviceSessionError.notPaired {
            return .done
        } catch DeviceSessionError.conflict, APIError.status(409) {
            return .refused
        } catch {
            return .notTold
        }
    }
}
