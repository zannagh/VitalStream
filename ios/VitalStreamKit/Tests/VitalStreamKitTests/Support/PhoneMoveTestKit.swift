import CryptoKit
import Foundation
@testable import VitalStreamKit

/// What the move tests share: a move QR for the fixture's server, the groups the owner types back, and a finish that
/// answers the date question with yes.
enum PhoneMoveTestKit {
    static func offer(_ fixture: SyncFixture, account: UUID) throws -> PhoneMoveOffer {
        let code = Data(repeating: 7, count: 16).base64EncodedString()
            .replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: "=", with: "")
        let fields: [String: Any] = [
            "v": 1, "type": "vs-phone-move", "server": fixture.record.server.origin,
            "account": account.uuidString.lowercased(), "move": UUID().uuidString.lowercased(), "code": code,
        ]
        let text = String(decoding: try JSONSerialization.data(withJSONObject: fields), as: UTF8.self)
        return try PhoneMoveOffer(parsing: text)
    }

    static func typedGroups(_ prepared: PhoneMovePrepared) -> [Int: String] {
        let groups = prepared.recoveryCode.split(separator: "-").map(String.init)
        return Dictionary(uniqueKeysWithValues: prepared.groupsToTypeBack.map { ($0, groups[$0 - 1]) })
    }

    /// Finishes the move; the phone's first manifest asks for the date, which is answered with yes.
    static func finishSayingYes(
        _ flow: PhoneMoveFlow, _ prepared: PhoneMovePrepared, slots: any PhoneManifestSlots, keyStore: PhoneRootKeyStore
    ) async throws {
        let clock = SigningClock(now: FakeSyncServer.now, server: FakeSyncServer.now)
        do {
            try await flow.finish(prepared, typed: typedGroups(prepared), slots: slots, keyStore: keyStore, clock: clock)
        } catch PhoneManifestSigningError.askOwner(let asked) {
            let yes = SigningClock(
                now: FakeSyncServer.now, server: FakeSyncServer.now,
                confirmation: asked.answered(atMs: Int64(FakeSyncServer.now.timeIntervalSince1970 * 1000)))
            try await flow.finish(prepared, typed: typedGroups(prepared), slots: slots, keyStore: keyStore, clock: yes)
        }
    }
}
