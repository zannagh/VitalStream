import Foundation

extension PairingStore {
    /// Pairing with another server starts from scratch. After the owner authenticates, the phone asks the old server to
    /// unpair it, archives the old account's phone-key slot (kept, never deleted: the keys and the kit belong to that account,
    /// and recovering it later stays possible), deletes its key, secrets, pins and caches, and goes back to the first screen.
    public func changeServer() async {
        await changeServer { archiveSlot(of: $0) }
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
        leavingDevice = record.deviceId
        defer { leavingDevice = nil }
        switch await unpairFromServer(record) {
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
    func archiveSlot(of record: PairingRecord) {
        if let slots = try? phoneKeys?.slots() {
            archiveSlot(of: record, in: slots)
        }
    }

    func archiveSlot(of record: PairingRecord, in slots: FilePhoneManifestSlots) {
        guard let userId = try? ManifestGate(store: credentials).pinnedUserId(for: record) else {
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

    private func unpairFromServer(_ record: PairingRecord) async -> Unpairing {
        do {
            try await deviceSession.send("sync/v1/device", method: "DELETE")
            // The owner left by themselves: a 401 from now on is no sign that a new phone took over.
            if let phoneKeys, let userId = (try? ManifestGate(store: credentials).pinnedUserId(for: record)) ?? record.accountId {
                try? PhoneKeyRetirement.forgetHandover(userId, folder: phoneKeys.folder)
            }
            return .done
        } catch DeviceSessionError.unpaired {
            // The server had signed this phone out before. Leaving on one's own deletes no keys.
            leavingDevice = nil
            serverSignedOut(record)
            return .done
        } catch DeviceSessionError.notPaired {
            return .done
        } catch DeviceSessionError.conflict, APIError.status(409) {
            return .refused
        } catch {
            return .notTold
        }
    }
}
