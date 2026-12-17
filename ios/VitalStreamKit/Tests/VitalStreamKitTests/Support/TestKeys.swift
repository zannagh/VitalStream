import CryptoKit
import Foundation
@testable import VitalStreamKit

/// The keys of a made-up account.
struct TestKeys {
    var identity = Curve25519.Signing.PrivateKey()
    var queueSigning = Curve25519.Signing.PrivateKey()
    var groups: [String: Curve25519.KeyAgreement.PrivateKey] = ["activity": .init(), "vitals": .init()]
    var keyEpoch: Int64 = 1
    var previous: Curve25519.Signing.PrivateKey?
    var forCause = false
    private var crossSignature: Data?

    /// A new identity key in the next epoch, cross-signed when `signed`.
    mutating func rotate(forCause: Bool = false, signed: Bool = true) {
        crossSignature = nil
        previous = signed ? identity : nil
        identity = .init()
        keyEpoch += 1
        self.forCause = forCause
        let placeholder = unsigned(counter: 1, groups: [], signature: signed ? Data(count: 64) : nil)
        if let previous, let message = try? placeholder.rotationMessage(
            previousIdentityKey: previous.publicKey.rawRepresentation) {
            crossSignature = try? previous.signature(for: message)
        }
    }

    func manifest(counter: Int64, groupEpoch: Int64) -> KeyManifest {
        let listed = groups.keys.sorted().map {
            ManifestGroupKey(group: $0, groupEpoch: groupEpoch, publicKey: groups[$0]!.publicKey.rawRepresentation)
        }
        return unsigned(counter: counter, groups: listed, signature: crossSignature)
    }

    func sign(_ manifest: KeyManifest) throws -> Data {
        let body = try manifest.body()
        let signature = try identity.signature(for: body)
        return try CanonWriter.encode { writer in
            try writer.add(body)
            try writer.add(signature)
        }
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

    private func unsigned(counter: Int64, groups: [ManifestGroupKey], signature: Data?) -> KeyManifest {
        KeyManifest(
            userId: FakeSyncServer.userId, keyEpoch: keyEpoch, counter: counter,
            identityKey: identity.publicKey.rawRepresentation,
            queueSigningKey: queueSigning.publicKey.rawRepresentation, groups: groups,
            previousIdentityKey: signature == nil ? nil : previous?.publicKey.rawRepresentation,
            previousIdentitySignature: signature, forCause: forCause)
    }
}
