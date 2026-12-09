import Foundation
import Testing
@testable import VitalStreamKit

/// A webhook an agent made with a management key is listed with that key's name, and whether it was revoked since; one
/// the owner made names none (PR 12b).
struct CredentialMakerTests {
    private func decoded(_ extra: [String: Any]) throws -> CredentialForPhone {
        var entry: [String: Any] = [
            "id": UUID().uuidString.lowercased(), "name": "Synthetic hook", "kind": "webhook", "groups": ["vitals"],
            "publicKey": Data(repeating: 7, count: 32).base64EncodedString(), "webhookUrl": "https://hooks.example.test/in",
            "pausedFor": "new", "pausedAt": "2027-01-15T00:00:00+00:00", "expiresAt": "2027-03-01T00:00:00+00:00",
        ]
        entry.merge(extra) { $1 }
        return try JSONDecoder().decode(CredentialForPhone.self, from: JSONSerialization.data(withJSONObject: entry))
    }

    @Test func anAgentsWebhookNamesItsKey_AndARevokedOneSaysSo() throws {
        let made = try decoded(["madeBy": "Synthetic agent", "madeByRevoked": false])
        #expect(made.madeBy == "Synthetic agent" && !made.makerRevoked)
        #expect(try decoded(["madeBy": "Synthetic agent", "madeByRevoked": true]).makerRevoked)
    }

    @Test func theOwnersWebhookNamesNone() throws {
        let own = try decoded([:])
        #expect(own.madeBy == nil && !own.makerRevoked)
    }
}
