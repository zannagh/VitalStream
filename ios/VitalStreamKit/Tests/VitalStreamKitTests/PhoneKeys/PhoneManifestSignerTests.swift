import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// Signing again after a crash must give the stored bytes, never a second signature for the same counter.
struct PhoneManifestSignerTests {
    private let identity = Curve25519.Signing.PrivateKey()
    private let phone = ManifestPhone(
        phoneId: UUID(), sealingKey: Curve25519.KeyAgreement.PrivateKey().publicKey.rawRepresentation,
        uploadKey: Curve25519.Signing.PrivateKey().publicKey.rawRepresentation)
    private let user = UUID()

    @Test func signingAgainReturnsTheStoredBytes() throws {
        let outbox = FakeManifestOutbox()
        let first = try sign(genesis(), outbox)
        #expect(outbox.saved == first)
        #expect(try sign(genesis(), outbox) == first)
    }

    @Test func signingAKeyChangeAgainReturnsTheStoredBytes() throws {
        let outbox = FakeManifestOutbox()
        let first = try sign(genesis(), outbox)
        let next = Curve25519.Signing.PrivateKey()
        let rotation = manifest(counter: 2, previous: hash(first), change: .rotation, epoch: 2, key: next)
        let signed = try PhoneManifestSigner.sign(rotation, identityKey: next, previousIdentityKey: identity, outbox: outbox)
        let again = try PhoneManifestSigner.sign(rotation, identityKey: next, previousIdentityKey: identity, outbox: outbox)
        #expect(again == signed)
    }

    @Test func anotherManifestAtTheSameCounterIsNotSigned() throws {
        let outbox = FakeManifestOutbox()
        let first = try sign(genesis(), outbox)
        #expect(throws: PhoneManifestSigningError.conflictsWithOutbox) { try sign(genesis(at: 2000), outbox) }
        #expect(throws: PhoneManifestSigningError.conflictsWithOutbox) {
            try sign(manifest(counter: 2, previous: Data(count: 32), change: .none), outbox)
        }
        #expect(throws: PhoneManifestSigningError.conflictsWithOutbox) {
            try sign(manifest(counter: 3, previous: hash(first), change: .none), outbox)
        }
        let second = try sign(manifest(counter: 2, previous: hash(first), change: .none), outbox)
        #expect(outbox.saved == second)
    }

    @Test func nothingIsReturnedWhenStoringFails() throws {
        let outbox = FakeManifestOutbox()
        outbox.failsToSave = true
        #expect(throws: VectorError.missing) { try sign(genesis(), outbox) }
    }

    private func sign(_ manifest: PhoneManifest, _ outbox: FakeManifestOutbox) throws -> Data {
        try PhoneManifestSigner.sign(manifest, identityKey: identity, outbox: outbox)
    }

    private func genesis(at time: Int64 = 1000) -> PhoneManifest {
        manifest(counter: 1, previous: Data(), change: .genesis, at: time)
    }

    private func manifest(
        counter: Int64, previous: Data, change: KeyChangeKind, epoch: Int64 = 1, at time: Int64 = 1000,
        key: Curve25519.Signing.PrivateKey? = nil
    ) -> PhoneManifest {
        PhoneManifest(
            userId: user, keyEpoch: epoch, counter: counter, signedAtMs: time, previousHash: previous, change: change,
            identityKey: (key ?? identity).publicKey.rawRepresentation, signingPhoneId: phone.phoneId, phones: [phone],
            groups: [], grants: [])
    }

    private func hash(_ signed: Data) -> Data {
        Data(SHA256.hash(data: signed))
    }
}
