import Foundation

extension PairingStore {
    /// As `load`, after finishing or undoing what a crash left of setting a recovery aside or continuing it.
    public func load(slotFolder: URL, protectedDataAvailable: Bool) {
        load(folder: slotFolder) { try self.parking(slotFolder, protectedDataAvailable) }
    }

    func load(folder: URL, parking: () throws -> RecoveryParking) {
        guard state == .loading || state == .unavailable else {
            return
        }
        // Without a parked file there is nothing to repair, and no key is made for it.
        if let ids = try? ParkedRecoveries.ids(folder), !ids.isEmpty {
            try? parking().repair()
        }
        load()
        listSetAside(folder: folder, parking: parking)
    }

    /// Sets the recovery aside after Face ID: its keys and progress stay on this iPhone, sealed, and the app is free for
    /// another server. False, with the reason as `notice`, when nothing changed.
    @discardableResult
    public func setRecoveryAside(slotFolder: URL, protectedDataAvailable: Bool) async -> Bool {
        await setRecoveryAside(folder: slotFolder) { try self.parking(slotFolder, protectedDataAvailable) }
    }

    func setRecoveryAside(folder: URL, parking: () throws -> RecoveryParking) async -> Bool {
        guard case .recovering(let record) = state else {
            return false
        }
        guard !isRecoveryBusy else {
            notice = PairingTexts.recoveryBusy
            return false
        }
        return await recoveryTurns.run {
            notice = nil
            guard await owner.authenticate(reason: PairingTexts.setAsideReason) else {
                return false
            }
            var kept: String?
            do {
                try await parking().setAside(record, now: now())
            } catch PhoneManifestSigningError.slotKeyLost {
                guard await leaveWithoutSlotKey(record, folder: folder) else {
                    return false
                }
                kept = PairingTexts.setAsideKeyLost
            } catch {
                notice = Self.isLockedForNow(error) ? PairingTexts.recoveryStoreLocked : PairingTexts.notSetAside
                return false
            }
            startNewStep()
            show(.enterServer, notice: kept)
            listSetAside(folder: folder, parking: parking)
            return true
        }
    }

    /// Continues a recovery that was set aside, from the start page only. It asks no server yet; the recovery screen does.
    public func continueRecovery(_ id: UUID, slotFolder: URL, protectedDataAvailable: Bool) async {
        await continueRecovery(id, folder: slotFolder) { try self.parking(slotFolder, protectedDataAvailable) }
    }

    func continueRecovery(_ id: UUID, folder: URL, parking: () throws -> RecoveryParking) async {
        await recoveryTurns.run {
            guard state == .enterServer, demo == nil, !isWorking else {
                return
            }
            do {
                let record = try parking().resume(id)
                startNewStep()
                mayBeEnrolled = false
                show(.recovering(record))
            } catch RecoverySetAsideError.notFree {
                notice = PairingTexts.enrolmentOpen
            } catch {
                notice = Self.isLockedForNow(error) ? PairingTexts.recoveryStoreLocked : PairingTexts.notContinued
            }
            listSetAside(folder: folder, parking: parking)
        }
    }

    /// Deletes one recovery that was set aside, and its keys, after Face ID. The app never does this by itself.
    public func deleteSetAside(_ id: UUID, slotFolder: URL) async {
        await recoveryTurns.run {
            guard await owner.authenticate(reason: PairingTexts.deleteSetAsideReason) else {
                return
            }
            do {
                try ParkedRecoveries.delete(id, in: slotFolder)
                setAside.removeAll { $0.id == id }
            } catch {
                notice = PairingTexts.setAsideNotDeleted
            }
        }
    }

    func listSetAside(folder: URL, parking: () throws -> RecoveryParking) {
        let ids = (try? ParkedRecoveries.ids(folder)) ?? []
        let parked = ids.isEmpty ? nil : try? parking().parked
        setAside = ids.map { id in SetAsideRecovery(id: id, try? parked?.open(id)) }
    }

    func parking(_ folder: URL, _ protectedDataAvailable: Bool) throws -> RecoveryParking {
        RecoveryParking(
            slots: try .onThisPhone(folder: folder, protectedDataAvailable: protectedDataAvailable), credentials: credentials,
            session: deviceSession)
    }

    // Nothing can be sealed any more, and the slot never opens again: the raw files are kept, the pairing goes.
    private func leaveWithoutSlotKey(_ record: PairingRecord, folder: URL) async -> Bool {
        do {
            if let account = record.accountId {
                try AccountKeyFiles(folder: folder, userId: account, willChange: {}).archive()
            }
            try credentials.wipe()
            return true
        } catch {
            notice = PairingTexts.notSetAside
            return false
        }
    }

    private static func isLockedForNow(_ error: any Error) -> Bool {
        switch error {
        case PhoneManifestSigningError.slotKeyUnavailable, PhoneManifestSigningError.slotStoreUnavailable: true
        default: error is CredentialStoreError
        }
    }
}
