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
        if let due = try? PhoneKeyRetirement.due(in: folder), !due.isEmpty {
            try? PhoneKeyRetirement.finishDue(slots: parking().slots)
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
                reload(error, PairingTexts.notSetAside) { $0 == .enterServer }
                listSetAside(folder: folder, parking: parking)
                return state == .enterServer
            }
            startNewStep()
            show(.enterServer, notice: kept)
            listSetAside(folder: folder, parking: parking)
            return true
        }
    }

    /// Continues a recovery that was set aside, from the start page only. It asks no server yet; the recovery screen does.
    /// True, with nothing changed, when this iPhone holds other keys of the account in use: ask the owner, then call it with
    /// `keepingOtherKeys`, which seals them as an entry of their own.
    @discardableResult
    public func continueRecovery(
        _ id: UUID, keepingOtherKeys: Bool = false, slotFolder: URL, protectedDataAvailable: Bool
    ) async -> Bool {
        await continueRecovery(id, keepingOtherKeys: keepingOtherKeys, folder: slotFolder) {
            try self.parking(slotFolder, protectedDataAvailable)
        }
    }

    func continueRecovery(
        _ id: UUID, keepingOtherKeys: Bool, folder: URL, parking: () throws -> RecoveryParking
    ) async -> Bool {
        await recoveryTurns.run {
            guard state == .enterServer, demo == nil, !isWorking else {
                return false
            }
            do {
                let record = try parking().resume(id, keepingOtherKeys: keepingOtherKeys, now: now())
                startNewStep()
                mayBeEnrolled = false
                show(.recovering(record))
            } catch RecoverySetAsideError.otherKeys {
                return true
            } catch RecoverySetAsideError.notFree {
                notice = PairingTexts.enrolmentOpen
            } catch {
                reload(error, PairingTexts.notContinued) { state in
                    if case .recovering = state { true } else { false }
                }
            }
            listSetAside(folder: folder, parking: parking)
            return false
        }
    }

    /// Deletes one entry that was set aside, its keys and all older copies of it, after Face ID. The app never does this by
    /// itself.
    public func deleteSetAside(_ id: UUID, slotFolder: URL, protectedDataAvailable: Bool) async {
        await deleteSetAside(id, folder: slotFolder) { try self.parking(slotFolder, protectedDataAvailable) }
    }

    func deleteSetAside(_ id: UUID, folder: URL, parking: () throws -> RecoveryParking) async {
        await recoveryTurns.run {
            guard await owner.authenticate(reason: PairingTexts.deleteSetAsideReason) else {
                return
            }
            do {
                try parking().parked.deleteEntry(id)
            } catch PhoneManifestSigningError.slotKeyLost {
                // Nothing opens any more, so nothing tells which files are copies of one device.
                notice = (try? ParkedRecoveries.delete(id, in: folder)) == nil ? PairingTexts.setAsideNotDeleted : nil
            } catch {
                notice = Self.isLockedForNow(error) ? PairingTexts.recoveryStoreLocked : PairingTexts.setAsideNotDeleted
            }
            listSetAside(folder: folder, parking: parking)
        }
    }

    func listSetAside(folder: URL, parking: () throws -> RecoveryParking) {
        let ids = (try? ParkedRecoveries.ids(folder)) ?? []
        guard !ids.isEmpty, let current = try? parking().parked.current() else {
            setAside = ids.map { SetAsideRecovery(id: $0, nil) }
            return
        }
        setAside = current.map { SetAsideRecovery(id: $0.id, $0.copy) }
    }

    // After a failure what is stored counts: a store may have kept a change it reported as failed. Then nothing failed.
    private func reload(_ error: any Error, _ problem: String, unless isDone: (PairingState) -> Bool) {
        state = .loading
        load()
        if state != .unavailable, !isDone(state) {
            notice = Self.isLockedForNow(error) ? PairingTexts.recoveryStoreLocked : problem
        }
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
