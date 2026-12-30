import Foundation

/// The recoveries set aside on this phone: one file `<id>.parked` each in the slot folder, sealed with the slot key under a
/// context of its own. There may be several, also of one account.
struct ParkedRecoveries: Sendable {
    private static let suffix = ".parked"

    let folder: URL
    let sealer: PhoneSlotSealer
    /// Runs before every change to a file; a test stops there or looks at what a crash would leave.
    let willChange: @Sendable () throws -> Void

    static func ids(_ folder: URL) throws -> [UUID] {
        guard try SlotFiles.exists(folder) else {
            return []
        }
        return try SlotFiles.names(folder).filter { $0.hasSuffix(suffix) }.sorted()
            .compactMap { UUID(uuidString: String($0.dropLast(suffix.count))) }
    }

    /// Deletes one file; it need not open.
    static func delete(_ id: UUID, in folder: URL) throws {
        try SlotFiles.remove(folder, name(id))
    }

    /// Writes `copy` whole, then opens the file again and compares. Once this returns, the copy is safe; when it throws,
    /// there is none.
    func add(_ copy: ParkedRecovery) throws -> UUID {
        let id = UUID()
        var plain = try JSONEncoder().encode(copy)
        defer {
            plain.resetBytes(in: 0..<plain.count)
        }
        let sealed = try sealer.seal(plain, context: try Self.context(id))
        do {
            try willChange()
            try SlotFiles.locked(folder, Self.name(id)) {
                try SlotFiles.write(sealed, folder, Self.name(id), exclusive: true)
            }
            try willChange()
            guard try open(id) == copy else {
                throw PhoneManifestSigningError.slotUnreadable
            }
        } catch {
            try? Self.delete(id, in: folder)
            throw error
        }
        return id
    }

    func open(_ id: UUID) throws -> ParkedRecovery {
        guard let sealed = try SlotFiles.read(folder.appendingPathComponent(Self.name(id))) else {
            throw PhoneManifestSigningError.noSlot
        }
        var plain = try sealer.open(sealed, context: try Self.context(id))
        defer {
            plain.resetBytes(in: 0..<plain.count)
        }
        return try JSONDecoder().decode(ParkedRecovery.self, from: plain)
    }

    func delete(_ id: UUID) throws {
        try willChange()
        try Self.delete(id, in: folder)
    }

    /// Deletes the entry `id` with every older copy of its device, the oldest first: when one cannot be deleted, the newer
    /// ones stay, and with them the entry. A copy newer than `id` stays. A file that does not open is deleted alone.
    func deleteEntry(_ id: UUID) throws {
        guard let copy = try openUnlessDamaged(id), (try? copy.record()) != nil else {
            try delete(id)
            return
        }
        for older in try sameDevice(as: copy).reversed() where older.copy.generation <= copy.generation {
            try delete(older.id)
        }
    }

    /// Deletes what was set aside of `account` with keys up to `keyEpoch`. A file that could not be read or deleted does not
    /// keep the others; the first such error is thrown at the end. One that never opens gives nobody a key and is left.
    func deleteAll(of account: UUID, upTo keyEpoch: Int64) throws {
        try SlotFiles.forEach(try Self.ids(folder)) { id in
            guard let copy = try openUnlessDamaged(id), copy.accountId == account, let keys = copy.keys,
                  let epoch = PhoneKeyFile.keyEpoch(of: keys), epoch <= keyEpoch
            else {
                return
            }
            try delete(id)
        }
    }

    // Nil for a file that never opens; one that cannot be opened now throws.
    private func openUnlessDamaged(_ id: UUID) throws -> ParkedRecovery? {
        do {
            return try open(id)
        } catch PhoneManifestSigningError.slotUnreadable, is DecodingError {
            return nil
        }
    }

    /// The copies that open, the newest one of each device first.
    func opened() throws -> [(id: UUID, copy: ParkedRecovery)] {
        try Self.ids(folder).compactMap { id in (try? open(id)).map { (id, $0) } }.sorted { $0.1.generation > $1.1.generation }
    }

    /// The copies of the device `copy` belongs to, the newest first. Only that one holds secrets the server still takes.
    func sameDevice(as copy: ParkedRecovery) throws -> [(id: UUID, copy: ParkedRecovery)] {
        let device = try copy.record().deviceId
        return try opened().filter { (try? $0.copy.record().deviceId) == device }
    }

    /// The files to show: each device's newest copy, and those that do not open.
    func current() throws -> [(id: UUID, copy: ParkedRecovery?)] {
        let opened = try opened()
        var devices = Set<UUID>()
        let newest = Set(opened.filter { entry in
            (try? entry.copy.record().deviceId).map { devices.insert($0).inserted } ?? true
        }.map(\.id))
        let copies = Dictionary(uniqueKeysWithValues: opened.map { ($0.id, $0.copy) })
        return try Self.ids(folder).filter { copies[$0] == nil || newest.contains($0) }.map { ($0, copies[$0]) }
    }

    private static func name(_ id: UUID) -> String {
        id.uuidString.lowercased() + suffix
    }

    /// The file's own id, so one renamed to another does not open.
    private static func context(_ id: UUID) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.addASCII("VS1")
            try writer.addASCII("phone-parked")
            try writer.add(id)
        }
    }
}
