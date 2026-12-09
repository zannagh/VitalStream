import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// A phone that holds the account's keys syncs under its own confirmed manifest: its listed group keys, key epoch, account
/// and grants, with the queue-signing key the server names only when it is the one pinned at pairing.
struct PhoneSyncKeySourceTests {
    private let folder = SlotFolder()
    private let keys = TestKeys()
    private let userId = UUID()
    private let deviceId = UUID()

    @Test func theConfirmedManifestGivesTheKeys_AndThePinnedQueueSigningKey() async throws {
        defer { folder.remove() }
        let pin = try confirmed(phoneId: deviceId)
        let loaded = try #require(try await source().load(userId: userId, record: try keys.pairing(deviceId: deviceId), device: answering(keys.queueSigning)))
        #expect(loaded.manifest.userId == userId)
        #expect(loaded.manifest.keyEpoch == pin.keyEpoch)
        #expect(loaded.manifest.groups == pin.listed)
        #expect(loaded.manifest.queueSigningKey == keys.queueSigning.publicKey.rawRepresentation)
        #expect(loaded.phoneGrants == PhoneWriteTrust(pin: pin))
    }

    @Test func withoutASlotTheServersManifestIsUsed_AndNoStoreIsOpened() async throws {
        defer { folder.remove() }
        let opened = Locked(false)
        let source = PhoneSyncKeySource(folder: folder.url) {
            opened.withLock { $0 = true }
            return try folder.store()
        }
        let loaded = try await source.load(userId: userId, record: try keys.pairing(deviceId: deviceId), device: answering(keys.queueSigning))
        #expect(loaded == nil)
        #expect(!opened.withLock { $0 })
    }

    @Test func anotherPhoneOrAnotherQueueSigningKeyIsRefused() async throws {
        defer { folder.remove() }
        _ = try confirmed(phoneId: UUID())
        await #expect(throws: SyncStop.notAllowed) {
            try await source().load(userId: userId, record: try keys.pairing(deviceId: deviceId), device: answering(keys.queueSigning))
        }
        folder.remove()
        _ = try confirmed(phoneId: deviceId)
        await #expect(throws: SyncStop.queueSigningKeyChanged) {
            try await source().load(userId: userId, record: try keys.pairing(deviceId: deviceId), device: answering(Curve25519.Signing.PrivateKey()))
        }
    }

    private func source() -> PhoneSyncKeySource {
        PhoneSyncKeySource(folder: folder.url) { try folder.store() }
    }

    private func confirmed(phoneId: UUID) throws -> PhoneManifestPin {
        let sample = PhoneSlotStoreContractTests.pin()
        let pin = PhoneManifestPin(
            userId: userId, identityKey: sample.identityKey, keyEpoch: sample.keyEpoch, counter: sample.counter, signedAtMs: sample.signedAtMs,
            manifestHash: sample.manifestHash, phone: ManifestPhone(phoneId: phoneId, sealingKey: sample.phone.sealingKey, uploadKey: sample.phone.uploadKey),
            groups: sample.groups, listed: sample.listed, grants: sample.grants, recent: sample.recent, notBeforeMs: sample.notBeforeMs,
            usedKeys: sample.usedKeys)
        try folder.store().create(userId, base: .confirmed(pin))
        return pin
    }

    private func answering(_ queueSigning: Curve25519.Signing.PrivateKey) -> some DeviceRequesting {
        QueueKeyDevice(body: try! JSONEncoder().encode(["queueSigningKey": queueSigning.publicKey.rawRepresentation]))
    }
}

private struct QueueKeyDevice: DeviceRequesting {
    let body: Data

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        #expect(path == "sync/v1/phone-manifest" && method == "GET")
        return self.body
    }

    func send(_ path: String, method: String, body: Data?, atItsTurn: @escaping @Sendable () async throws -> Void) async throws -> Data {
        try await atItsTurn()
        return try await send(path, method: method, body: body)
    }
}
