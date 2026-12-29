import Foundation

struct BrowserApprovalDelivery {
    let client: BrowserReaderClient
    let outbox: BrowserApprovalOutbox
    let now: @Sendable () -> Date

    func send(_ pending: BrowserApprovalOutbox.Pending, grant: BrowserGrant) async throws {
        try requireUnexpired(pending, grant)
        do {
            try await client.send(pending.body) { [now] in
                guard grant.expiresAtMs > CredentialGrantBuilder.ms(now()) else { throw BrowserApprovalFlowError.ended }
            }
        } catch let refusal as DeviceEndpointRefusal {
            // A request the server cleaned up may belong to a grant it took before the reply was lost.
            if refusal.reason == "unknown_request" {
                try requireUnexpired(pending, grant)
                try await settle(pending, grant, refused: BrowserGrantUploadRefused(reason: refusal.reason))
                return
            }
            try outbox.replace(pending, with: nil, discarding: grant.grantId)
            throw BrowserGrantUploadRefused(reason: refusal.reason)
        } catch {
            try requireUnexpired(pending, grant)
            try await settle(pending, grant)
            return
        }
        try requireUnexpired(pending, grant)
        try outbox.replace(pending, with: nil)
    }

    private func requireUnexpired(_ pending: BrowserApprovalOutbox.Pending, _ grant: BrowserGrant) throws {
        guard grant.expiresAtMs > CredentialGrantBuilder.ms(now()) else {
            try outbox.replace(pending, with: nil, discarding: grant.grantId)
            throw BrowserApprovalFlowError.ended
        }
    }

    private func settle(
        _ pending: BrowserApprovalOutbox.Pending, _ grant: BrowserGrant, refused: BrowserGrantUploadRefused? = nil
    ) async throws {
        guard let readers = try? await client.list() else { throw BrowserApprovalFlowError.unconfirmed }
        guard let reader = readers.first(where: { $0.id == grant.grantId }) else {
            try outbox.replace(pending, with: nil, discarding: grant.grantId)
            if let refused { throw refused }
            throw BrowserApprovalFlowError.newCode
        }
        if reader.stoppedAt != nil {
            try outbox.replace(pending, with: nil)
            throw BrowserApprovalFlowError.stopped
        }
        try requireUnexpired(pending, grant)
        guard Set(reader.groups) == Set(grant.groups.map(\.group)),
              Int64((reader.expiresAt.timeIntervalSince1970 * 1000).rounded()) == grant.expiresAtMs else {
            throw BrowserApprovalFlowError.unconfirmed
        }
        try outbox.replace(pending, with: nil)
    }
}
