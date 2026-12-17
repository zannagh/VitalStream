import Foundation
@testable import VitalStreamKit

/// The slot of the phone that holds the fixture account's keys: always confirmed, and always the keys, counter and group
/// epoch the fake server's `State` holds, so a test that rotates them there rotates them under the phone.
struct FixtureSlots: PhoneManifestSlots {
    let server: FakeSyncServer
    let phoneId: UUID

    func update<Result>(_ userId: UUID, _ body: (inout PhoneManifestSlot) throws -> Result) throws -> Result {
        var slot = PhoneManifestSlot(base: .confirmed(pin()))
        return try body(&slot)
    }

    func pin() -> PhoneManifestPin {
        let (keys, counter, groupEpoch) = server.state.withLock { ($0.keys, $0.counter, $0.groupEpoch) }
        let listed = keys.manifest(counter: counter, groupEpoch: groupEpoch).groups
        return PhoneManifestPin(
            userId: FakeSyncServer.userId, identityKey: keys.identity.publicKey.rawRepresentation, keyEpoch: keys.keyEpoch,
            counter: counter, signedAtMs: 1, manifestHash: Data(repeating: 1, count: 32),
            phone: ManifestPhone(phoneId: phoneId, sealingKey: Data(repeating: 2, count: 32), uploadKey: Data(repeating: 3, count: 32)),
            groups: listed.map {
                GroupKeyMark(group: $0.group, groupEpoch: $0.groupEpoch, publicKey: $0.publicKey, keyEpoch: keys.keyEpoch)
            },
            listed: listed, grants: [], recent: [], notBeforeMs: nil, usedKeys: [])
    }
}
