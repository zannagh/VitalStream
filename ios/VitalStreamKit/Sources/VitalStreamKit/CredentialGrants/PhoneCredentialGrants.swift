import Foundation

/// What this phone signed for one key, kept beside the slot: the last grant the server took (`granted`), the one signed
/// and wrapped but not yet taken (`pending`, so a retry sends the very same grant), and the ids of grants the server
/// refused (still listed in a manifest until the phone drops them). The phone takes its earlier grant from here, never
/// from the server.
struct PhoneCredentialGrant: Codable, Equatable, Sendable {
    var granted: Data?
    var pending: PendingCredentialGrant?
    var refused: [UUID] = []
    /// When the owner last asked to stop the key, until the stop's change 0 was taken or the key approved again. While the
    /// confirmed manifest still lists the key, the stop was not applied (the server refused its change and the phone
    /// dropped it): the screen says so, and the owner can stop it again.
    var stopAskedAt: Date?
}

struct PendingCredentialGrant: Codable, Equatable, Sendable {
    let grant: Data
    let wraps: [BrowserGrantWrap]
}

struct PhoneCredentialGrants: Sendable {
    let folder: URL
    let userId: UUID

    func load(_ credentialId: UUID) throws -> PhoneCredentialGrant {
        try all()[credentialId.uuidString.lowercased()] ?? PhoneCredentialGrant()
    }

    func save(_ credentialId: UUID, _ record: PhoneCredentialGrant) throws {
        try SlotFiles.locked(folder, name) {
            var records = try all()
            records[credentialId.uuidString.lowercased()] = record
            try SlotFiles.write(try JSONEncoder().encode(records), folder, name, exclusive: false)
        }
    }

    private var name: String { "\(userId.uuidString.lowercased()).credential-grants" }

    private func all() throws -> [String: PhoneCredentialGrant] {
        guard let data = try SlotFiles.read(folder.appendingPathComponent(name)) else { return [:] }
        return try JSONDecoder().decode([String: PhoneCredentialGrant].self, from: data)
    }
}
