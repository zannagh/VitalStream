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

    /// Deletes what was set aside of `account`, as far as it opens: a file that does not may be another account's.
    func deleteAll(of account: UUID) {
        for id in (try? Self.ids(folder)) ?? [] where (try? open(id))?.accountId == account {
            try? delete(id)
        }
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
