import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// The phone's whole move against a server that hands its keys over: checked QR, handoff, test read, the owner's recovery
/// groups, the signed change 2 sent once, and RK stored for this phone only.
final class PhoneMoveFlowTests {
    private let fixture: SyncFixture
    private let server: FakeMoveServer
    private let folder = SlotFolder()

    init() throws {
        fixture = try SyncFixture()
        server = FakeMoveServer(fixture.server)
    }

    deinit {
        folder.remove()
    }

    @Test func theMoveSendsAChange2FromTheServersManifest_AfterTheOwnerTypedTheGroups() async throws {
        let flow = PhoneMoveFlow(device: server, gate: gate, record: fixture.record)
        let prepared = try await flow.prepare(try offer(account: FakeSyncServer.userId))
        let slots = FakeManifestSlots([
            FakeSyncServer.userId: PhoneManifestSlot(base: .serverKeys(signed: prepared.oldSigned, pin: prepared.oldPin)),
        ])
        let deviceKey = P256.KeyAgreement.PrivateKey()
        let store = PhoneRootKeyStore(folder: folder.url, sealer: .software(deviceKey))
        try FilePhoneManifestSlots.prepare(folder.url)
        let clock = SigningClock(now: FakeSyncServer.now, server: FakeSyncServer.now)

        await #expect(throws: PhoneMoveRefusal.recoveryNotConfirmed) {
            try await flow.finish(prepared, typed: [1: "0000"], slots: slots, keyStore: store, clock: clock)
        }
        #expect(server.completions.withLock { $0.isEmpty })

        var question: TimeQuestion?
        do {
            try await flow.finish(prepared, typed: typedGroups(prepared), slots: slots, keyStore: store, clock: clock)
        } catch PhoneManifestSigningError.askOwner(let asked) {
            question = asked
        }
        let asked = try #require(question)
        let yes = SigningClock(
            now: FakeSyncServer.now, server: FakeSyncServer.now,
            confirmation: asked.answered(atMs: Int64(FakeSyncServer.now.timeIntervalSince1970 * 1000)))
        #expect(server.completions.withLock { $0.isEmpty })
        try await flow.finish(prepared, typed: typedGroups(prepared), slots: slots, keyStore: store, clock: yes)

        let sent = try #require(server.completions.withLock { $0.first })
        let body = try #require(try JSONSerialization.jsonObject(with: sent) as? [String: Any])
        let text = try #require(body["manifest"] as? String)
        let manifest = try #require(Data(base64Encoded: text))
        let check = try PhoneManifestVerifier.verifyHandover(
            manifest, oldSigned: prepared.oldSigned, oldPin: prepared.oldPin, now: FakeSyncServer.now)
        #expect(check.outcome == .needsConfirmation)
        #expect(try slots.update(FakeSyncServer.userId) { $0.unconfirmed }.isEmpty)
        let rootKey = try store.rootKey(userId: FakeSyncServer.userId, opener: .software(deviceKey))
        #expect(rootKey == prepared.plan.keys.rootKey)
        #expect(throws: (any Error).self) {
            try store.rootKey(userId: FakeSyncServer.userId, opener: .software(P256.KeyAgreement.PrivateKey()))
        }
    }

    @Test func aQRForAnotherAccountOrARecordThatDoesNotOpen_StopsTheMoveBeforeAnythingIsMade() async throws {
        let flow = PhoneMoveFlow(device: server, gate: gate, record: fixture.record)
        let foreign = try offer(account: UUID())
        await #expect(throws: BrowserReaderOfferError.otherAccount) { _ = try await flow.prepare(foreign) }
        #expect(!server.base.posts.contains { $0.path.contains("phone-move") })

        server.damaged.withLock { $0 = true }
        let own = try offer(account: FakeSyncServer.userId)
        await #expect(throws: PhoneMoveRefusal.self) { _ = try await flow.prepare(own) }
    }

    private var gate: ManifestGate {
        ManifestGate(store: fixture.store, device: server, now: { FakeSyncServer.now })
    }

    private func offer(account: UUID) throws -> PhoneMoveOffer {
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

    private func typedGroups(_ prepared: PhoneMovePrepared) -> [Int: String] {
        let groups = prepared.recoveryCode.split(separator: "-").map(String.init)
        return Dictionary(uniqueKeysWithValues: prepared.groupsToTypeBack.map { ($0, groups[$0 - 1]) })
    }
}
