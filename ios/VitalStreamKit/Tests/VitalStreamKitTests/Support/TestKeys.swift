import CryptoKit
import Foundation
@testable import VitalStreamKit

/// The keys of a made-up account.
struct TestKeys {
    var identity = Curve25519.Signing.PrivateKey()
    var queueSigning = Curve25519.Signing.PrivateKey()
    var groups: [String: Curve25519.KeyAgreement.PrivateKey] = ["activity": .init(), "vitals": .init()]
    var keyEpoch: Int64 = 1

    func manifest(counter: Int64, groupEpoch: Int64) -> KeyManifest {
        let listed = groups.keys.sorted().map {
            ManifestGroupKey(group: $0, groupEpoch: groupEpoch, publicKey: groups[$0]!.publicKey.rawRepresentation)
        }
        return KeyManifest(
            userId: FakeSyncServer.userId, keyEpoch: keyEpoch, counter: counter,
            identityKey: identity.publicKey.rawRepresentation,
            queueSigningKey: queueSigning.publicKey.rawRepresentation, groups: listed)
    }

    func pairing(deviceId: UUID, accountId: UUID? = nil) throws -> PairingRecord {
        PairingRecord(
            server: ServerAddress("https://health.example.test")!,
            deviceId: deviceId,
            identityKeyFingerprint: try Fingerprint.of(identity.publicKey.rawRepresentation, role: .identity),
            queueSigningKeyFingerprint: try Fingerprint.of(
                queueSigning.publicKey.rawRepresentation, role: .queueSigning),
            pairedAt: PairingFixtures.now,
            accountId: accountId)
    }
}
