import Foundation

/// Sets a recovery aside, continues it, and repairs what a crash left of either (docs/phone-keys.md, setting a recovery
/// aside). At every moment the keys are in the active files, in a parked file, or in both.
struct RecoveryParking: Sendable {
    let slots: FilePhoneManifestSlots
    let credentials: any CredentialStore
    let session: DeviceSession
    var willChange: @Sendable () throws -> Void = {}

    var parked: ParkedRecoveries {
        slots.parked(willChange: willChange)
    }

    /// The parked file is the commit: before it nothing has changed, after it the pairing goes, then the other credentials,
    /// then the active files.
    func setAside(_ record: PairingRecord, now: Date) async throws {
        let account = try record.accountId ?? slots.account(naming: record.deviceId)
        let active = try account.map { try files($0).read() }
        let held = try await session.credentialsToPark()
        let older = try parked.opened().filter { (try? $0.copy.record().deviceId) == record.deviceId }
        let copy = ParkedRecovery(
            parkedAtMs: Int64(now.timeIntervalSince1970 * 1000), generation: (older.first?.copy.generation ?? 0) + 1,
            accountId: account,
            credentials: held, slot: active?.slot, keys: active?.keys)
        let id = try parked.add(copy)
        do {
            guard try await session.wipe(ifStill: held) else {
                throw RecoverySetAsideError.credentialsChanged
            }
        } catch {
            // Still paired: the copy goes, and nothing changed. The pairing gone: the recovery is set aside, and the next
            // launch deletes what is left of it.
            guard try credentials.read(.pairing) == nil else {
                try parked.delete(id)
                throw error
            }
        }
        // What fails here is finished at the next launch.
        older.forEach { try? parked.delete($0.id) }
        try? account.map { try files($0).remove(heldBy: copy) }
        try? account.map { try files($0).archive() }
    }

    /// Puts the recovery `id` back: the slot, the key file, the credentials, and the pairing last. Other active keys of its
    /// account are first sealed as an entry of their own, only with `keepingOtherKeys`: else it throws `otherKeys` and
    /// changes nothing. An active slot without keys is archived. A failure on the way leaves the recovery set aside.
    func resume(_ id: UUID, keepingOtherKeys: Bool, now: Date) throws -> PairingRecord {
        guard try credentials.read(.pairing) == nil, try credentials.read(.enrollment) == nil else {
            throw RecoverySetAsideError.notFree
        }
        let copies = try parked.sameDevice(as: try parked.open(id))
        guard let copy = copies.first?.copy else {
            throw PhoneManifestSigningError.noSlot
        }
        let record = try copy.record()
        let others = try copy.accountId.flatMap { try files($0).others(than: copy) }
        guard others == nil || keepingOtherKeys else {
            throw RecoverySetAsideError.otherKeys
        }
        do {
            if let account = copy.accountId {
                if let others {
                    try sealAlone(others, account, record.server, now)
                }
                try files(account).archive(exceptHeldBy: copy)
                try files(account).restore(from: copy)
            }
            try copy.credentials.map(restoreCredentials)
        } catch {
            try? repair()
            throw error
        }
        // Left behind, it goes at the next launch: the same device is paired.
        copies.reversed().forEach { try? parked.delete($0.id) }
        return record
    }

    /// At launch, before the pairing is read. A credential store that cannot be read stops it: "not paired" must be certain.
    func repair() throws {
        var unpaired: [ParkedRecovery] = []
        var devices = Set<UUID>()
        // One that does not open is left alone, and shown.
        for (id, copy) in try parked.opened() {
            if copy.credentials == nil {
                // Keys alone: while nothing is paired, active files they hold too are what a crash left.
                if try credentials.read(.pairing) == nil {
                    unpaired.append(copy)
                }
                continue
            }
            guard let record = try? copy.record() else {
                continue
            }
            // Only the newest copy of a device counts; an older one a failed deletion left goes.
            guard devices.insert(record.deviceId).inserted else {
                try parked.delete(id)
                continue
            }
            guard let pairing = try credentials.read(.pairing) else {
                unpaired.append(copy)
                continue
            }
            guard let active = try? JSONDecoder().decode(PairingRecord.self, from: pairing), active.deviceId == record.deviceId else {
                continue
            }
            // Not set aside yet, or continued already: what is active counts, the secrets above all.
            if let account = copy.accountId {
                try files(account).restore(from: copy)
            }
            try parked.delete(id)
        }
        try finishSettingAside(unpaired)
    }

    // Active files no copy holds stay where they are: continuing asks about them.
    private func finishSettingAside(_ copies: [ParkedRecovery]) throws {
        if let deviceKey = try credentials.read(.deviceKey), copies.contains(where: { $0.credentials?.deviceKey == deviceKey }) {
            try credentials.wipe()
        }
        for copy in copies {
            try copy.accountId.map { try files($0).remove(heldBy: copy) }
        }
    }

    // Seals active files as an entry without credentials, then removes them. One a failed try left is used again.
    private func sealAlone(_ active: (slot: Data?, keys: Data), _ account: UUID, _ server: ServerAddress, _ now: Date) throws {
        let copy = ParkedRecovery(
            parkedAtMs: Int64(now.timeIntervalSince1970 * 1000), generation: 0, accountId: account, credentials: nil,
            slot: active.slot, keys: active.keys, server: server)
        let isSealed = try parked.opened().contains {
            $0.copy.credentials == nil && $0.copy.accountId == account && $0.copy.slot == copy.slot && $0.copy.keys == copy.keys
        }
        if !isSealed {
            _ = try parked.add(copy)
        }
        try files(account).remove(heldBy: copy)
    }

    private func restoreCredentials(_ parked: ParkedCredentials) throws {
        try credentials.save(parked.deviceKey, in: .deviceKey)
        try credentials.save(parked.deviceSecret, in: .deviceSecret)
        for (value, slot) in [(parked.pendingSecret, CredentialSlot.pendingSecret), (parked.pendingAcknowledged, .pendingAcknowledged)] {
            if let value {
                try credentials.save(value, in: slot)
            } else {
                try credentials.delete(slot)
            }
        }
        try credentials.save(parked.pairing, in: .pairing)
    }

    private func files(_ account: UUID) -> AccountKeyFiles {
        AccountKeyFiles(folder: slots.folder, userId: account, willChange: willChange)
    }
}
