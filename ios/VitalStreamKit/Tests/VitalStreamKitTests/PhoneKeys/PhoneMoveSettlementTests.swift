import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// A phone left mid-move (a slot on the server's last manifest, its handover waiting): the server's head decides whether
/// the handover took effect, as after a lost reply.
struct PhoneMoveSettlementTests {
    private let handover: Data
    private let userId: UUID
    private let base: PhoneManifestBase
    private let now: Date

    init() throws {
        let vector = try VectorFile.load("vs1/phone-manifest.json")
        let check = try #require(try vector["checks"].array.first { try $0["name"].string == "handover from server keys" })
        handover = try check["signed"].hex
        let old = check["v1_pin"]
        let pin = try PhoneManifestReader.oldPin(old)
        userId = pin.userId
        base = .serverKeys(signed: try old["signed"].hex, pin: pin)
        now = Date(timeIntervalSince1970: Double(try vector["now_unix"].int64))
    }

    @Test func aLostReply_IsTheMoveDone_WhenTheServerNamesTheHandoverAsThisPhonesHead() async throws {
        let slots = FakeManifestSlots([userId: PhoneManifestSlot(base: base, unconfirmed: [handover])])
        let server = FakeMoveServer(FakeSyncServer())
        // No head yet (404): not settled, and the handover keeps waiting.
        #expect(try await PhoneMoveSettlement.settle(userId, slots: slots, device: server, now: now) == false)
        #expect(try slots.update(userId) { $0.unconfirmed } == [handover])

        server.head.withLock { $0 = Data(SHA256.hash(data: handover)) }
        #expect(try await PhoneMoveSettlement.settle(userId, slots: slots, device: server, now: now))
        #expect(try slots.update(userId) { $0.unconfirmed }.isEmpty)
        guard case .confirmed = try slots.update(userId, { $0.base }) else {
            Issue.record("the handover was not confirmed")
            return
        }
        // Settled before: true again, without asking the server.
        server.head.withLock { $0 = nil }
        #expect(try await PhoneMoveSettlement.settle(userId, slots: slots, device: server, now: now))
    }

    @Test func aHeadThatIsSomethingElse_LeavesTheHandoverWaiting() async throws {
        let slots = FakeManifestSlots([userId: PhoneManifestSlot(base: base, unconfirmed: [handover])])
        let server = FakeMoveServer(FakeSyncServer())
        server.head.withLock { $0 = Data(SHA256.hash(data: Data([9, 9, 9]))) }
        #expect(try await PhoneMoveSettlement.settle(userId, slots: slots, device: server, now: now) == false)
        #expect(try slots.update(userId) { $0.unconfirmed } == [handover])
    }

    @Test func aPhoneWithoutASlotOrOnANewAccountSettlesNothing() async throws {
        let server = FakeMoveServer(FakeSyncServer())
        #expect(try await PhoneMoveSettlement.settle(userId, slots: FakeManifestSlots([:]), device: server, now: now) == false)
        let fresh = FakeManifestSlots([userId: PhoneManifestSlot(base: .newAccount)])
        #expect(try await PhoneMoveSettlement.settle(userId, slots: fresh, device: server, now: now) == false)
    }
}
