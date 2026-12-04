import Foundation

import Testing
@testable import VitalStreamKit

/// The store keeps every field of a slot, as one piece, `sent` and `futureRun` included.
final class PhoneSlotStoreContractTests {
    private let folder = SlotFolder()

    deinit {
        folder.remove()
    }

    @Test func everyFieldOfEverySlotSurvivesTheStore() throws {
        let writing = try folder.store()
        var accounts: [UUID: PhoneManifestSlot] = [:]
        for slot in Self.slots() {
            let user = UUID()
            try writing.createNewAccount(try #require(NoServerManifest(userId: user, manifestStatus: 409)))
            try writing.update(user) { $0 = slot }
            accounts[user] = slot
        }
        let reading = try folder.store()
        for (user, slot) in accounts {
            #expect(try reading.update(user) { $0 } == slot)
        }
    }

    /// A new field in any of these types must be stored too; then raise its count here.
    @Test func theStoreKnowsEveryField() {
        let slot = Self.slots()[2]
        guard case .confirmed(let pin) = slot.base else {
            Issue.record("no pin")
            return
        }
        #expect(Mirror(reflecting: slot).children.count == 4)
        #expect(Mirror(reflecting: slot.futureRun).children.count == 2)
        #expect(Mirror(reflecting: pin).children.count == 13)
        #expect(Mirror(reflecting: pin.phone).children.count == 3)
        #expect(Mirror(reflecting: pin.groups[0]).children.count == 4)
        #expect(Mirror(reflecting: pin.listed[0]).children.count == 3)
        #expect(Mirror(reflecting: pin.grants[0]).children.count == 2)
        #expect(Mirror(reflecting: pin.recent[0]).children.count == 8)
        #expect(Mirror(reflecting: ManifestPin(userId: UUID(), identityKey: Data(), keyEpoch: 1, counter: 1, manifestHash: Data()))
            .children.count == 5)
    }

    /// Each kind of base, with every field set to something other than its default.
    static func slots() -> [PhoneManifestSlot] {
        let old = ManifestPin(userId: UUID(), identityKey: bytes(32, 1), keyEpoch: 3, counter: 1_767_312_000_000, manifestHash: bytes(32, 2))
        return [
            PhoneManifestSlot(base: .newAccount, unconfirmed: [bytes(300, 3), bytes(310, 4)], sent: [bytes(20, 5)],
                              futureRun: FutureRunCount(measured: 3, unmeasured: 2)),
            PhoneManifestSlot(base: .serverKeys(signed: bytes(200, 6), pin: old), unconfirmed: [bytes(5, 7)],
                              futureRun: FutureRunCount(measured: 0, unmeasured: 1)),
            PhoneManifestSlot(base: .confirmed(pin()), unconfirmed: (0..<16).map { bytes(600, UInt8($0)) },
                              sent: (0..<17).map { bytes(600, UInt8(100 + $0)) }, futureRun: FutureRunCount(measured: 16, unmeasured: 0)),
        ]
    }

    static func pin(floorMs: Int64? = 1_767_225_000_000, usedKeys: Int = 3000) -> PhoneManifestPin {
        let step = ManifestStep(counter: 41, signedAtMs: 1_767_225_600_000, change: .rotationForCause, identityChanged: true,
                                phoneChanged: true, groupsChanged: ["sleep", "vitals"], grantsAdded: [UUID()], grantsRemoved: [UUID(), UUID()])
        let correction = ManifestStep(counter: 42, signedAtMs: 1_767_225_700_000, change: .timeCorrection, identityChanged: false,
                                      phoneChanged: false, groupsChanged: [], grantsAdded: [], grantsRemoved: [])
        return PhoneManifestPin(
            userId: UUID(), identityKey: bytes(32, 8), keyEpoch: 7, counter: 42, signedAtMs: 1_767_225_700_000, manifestHash: bytes(32, 9),
            phone: ManifestPhone(phoneId: UUID(), sealingKey: bytes(32, 10), uploadKey: bytes(32, 11)),
            groups: [GroupKeyMark(group: "activity", groupEpoch: 4, publicKey: bytes(32, 12), keyEpoch: 6)],
            listed: [ManifestGroupKey(group: "sleep", groupEpoch: 5, publicKey: bytes(32, 13))],
            grants: [ManifestGrant(grantId: UUID(), hash: bytes(32, 14))], recent: [step, correction], notBeforeMs: floorMs,
            usedKeys: Set((0..<usedKeys).map { bytes(32, UInt8($0 % 251), salt: $0) }))
    }

    private static func bytes(_ count: Int, _ fill: UInt8, salt: Int = 0) -> Data {
        Data((0..<count).map { UInt8((Int(fill) + $0 * 7 + salt * 13) % 256) })
    }
}
