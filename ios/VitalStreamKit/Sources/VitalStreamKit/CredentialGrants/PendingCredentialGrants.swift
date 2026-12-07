import Foundation

/// A grant signed and wrapped but not yet taken by the server, kept beside the slot so that a retry sends the very same
/// grant instead of signing another: once the phone's manifest lists it, only the upload is repeated.
struct PendingCredentialGrant: Codable, Equatable, Sendable {
    let credentialId: UUID
    let grant: Data
    let wraps: [BrowserGrantWrap]
}

struct PendingCredentialGrants: Sendable {
    let folder: URL
    let userId: UUID

    func load(_ credentialId: UUID) throws -> PendingCredentialGrant? {
        try all()[credentialId.uuidString.lowercased()]
    }

    func save(_ pending: PendingCredentialGrant) throws {
        try update { $0[pending.credentialId.uuidString.lowercased()] = pending }
    }

    func remove(_ credentialId: UUID) throws {
        try update { $0[credentialId.uuidString.lowercased()] = nil }
    }

    private var name: String { "\(userId.uuidString.lowercased()).pending-grants" }

    private func all() throws -> [String: PendingCredentialGrant] {
        guard let data = try SlotFiles.read(folder.appendingPathComponent(name)) else { return [:] }
        return try JSONDecoder().decode([String: PendingCredentialGrant].self, from: data)
    }

    private func update(_ change: (inout [String: PendingCredentialGrant]) -> Void) throws {
        try SlotFiles.locked(folder, name) {
            var pending = try all()
            change(&pending)
            try SlotFiles.write(try JSONEncoder().encode(pending), folder, name, exclusive: false)
        }
    }
}
