import Foundation

struct BrowserApprovalOutbox: Sendable {
    struct Pending: Codable, Equatable, Sendable {
        let requestId: UUID
        let body: Data
        var listed = false
    }

    struct Contents: Codable {
        var pending: Pending?
        // A request receives the same signed answer throughout its lifetime, even after its upload is discarded.
        var signedRequests: Set<UUID> = []
        // The manifest may list a grant whose upload never arrived. Drop those entries on the next approval.
        var discarded: [UUID] = []
    }

    let folder: URL
    let userId: UUID

    func load() throws -> Contents {
        guard let bytes = try SlotFiles.read(folder.appendingPathComponent(name)) else { return Contents() }
        return try JSONDecoder().decode(Contents.self, from: bytes)
    }

    func begin(_ requestId: UUID, build: () throws -> Data) throws -> Pending {
        try SlotFiles.locked(folder, name) {
            var contents = try load()
            guard !contents.signedRequests.contains(requestId) else { throw BrowserApprovalFlowError.newCode }
            guard contents.pending == nil else { throw BrowserApprovalFlowError.pending }
            let pending = Pending(requestId: requestId, body: try build())
            contents.pending = pending
            contents.signedRequests.insert(requestId)
            try save(contents)
            return pending
        }
    }

    func replace(_ expected: Pending?, with pending: Pending?, discarding: UUID? = nil, dropped: [UUID] = []) throws {
        try SlotFiles.locked(folder, name) {
            var contents = try load()
            guard contents.pending == expected else { throw BrowserApprovalFlowError.pending }
            contents.pending = pending
            contents.discarded.removeAll(where: dropped.contains)
            if let discarding, !contents.discarded.contains(discarding) {
                contents.discarded.append(discarding)
            }
            try save(contents)
        }
    }

    private func save(_ contents: Contents) throws {
        try SlotFiles.write(try JSONEncoder().encode(contents), folder, name, exclusive: false)
    }

    private var name: String { "\(userId.uuidString.lowercased()).browser-approval" }
}
