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

    @Test func withoutASlotTheSyncStopsWithNoPhoneKeys_NoStoreIsOpened_AndTheServersManifestIsNeverAsked() async throws {
        defer { folder.remove() }
        let opened = Locked(false)
        let source = PhoneSyncKeySource(folder: folder.url) {
            opened.withLock { $0 = true }
            return try folder.store()
        }
        let record = try keys.pairing(deviceId: deviceId, accountId: userId)
        let loaded = try await source.load(userId: userId, record: record, device: answering(keys.queueSigning))
        #expect(loaded == nil)

        let (server, health) = (FakeSyncServer(), FakeHealthSource([:]))
        let engine = try engine(record: record, device: server, health: health, phoneKeys: source)
        await #expect(throws: SyncStop.noPhoneKeys) { _ = try await engine.run() }
        #expect(!opened.withLock { $0 })
        #expect(health.queries.isEmpty)
        // Not even the server's key list is asked for, and never `GET sync/v1/manifest`.
        #expect(server.state.withLock { $0.requests.isEmpty })
        #expect(SyncStop.noPhoneKeys.concernsKeys && !SyncStop.noPhoneKeys.isWaiting)
        #expect(SyncStop.noPhoneKeys.explanation == "This iPhone holds no keys for this account. Unpair it, then recover with the recovery kit on this or another iPhone, or set the account up again.")
        #expect(SyncStop.noPhoneKeys.label == "No keys on this iPhone")
    }

    @Test func aPhoneThatNamesNoAccountHoldsNoKeys_AndASyncWithoutAKeySourceCannotReadItsKeys() async throws {
        defer { folder.remove() }
        let server = FakeSyncServer()
        let unnamed = try keys.pairing(deviceId: deviceId)
        let withoutAccount = try engine(record: unnamed, device: server, health: FakeHealthSource([:]), phoneKeys: source())
        await #expect(throws: SyncStop.noPhoneKeys) { _ = try await withoutAccount.run() }

        let named = try keys.pairing(deviceId: deviceId, accountId: userId)
        let withoutSource = try engine(record: named, device: server, health: FakeHealthSource([:]), phoneKeys: nil)
        await #expect(throws: SyncStop.storageUnavailable) { _ = try await withoutSource.run() }
        #expect(server.state.withLock { $0.requests.isEmpty })
    }

    @Test func aKeyChangeThatWaitsForTheServer_StopsTheSync_UntilItIsConfirmed() async throws {
        defer { folder.remove() }
        let record = try keys.pairing(deviceId: deviceId, accountId: userId)
        // A new account whose first manifest is not stored yet.
        try SlotFolder.startNewAccount(try folder.store(), userId)
        await #expect(throws: SyncStop.manifestNotCurrent) {
            try await source().load(userId: userId, record: record, device: answering(keys.queueSigning))
        }
        // A move from server keys whose handover the server does not name as its head.
        let old = PhoneSlotStoreContractTests.pin()
        let other = UUID()
        try folder.store().create(other, base: .serverKeys(signed: Data([0]), pin: ManifestPin(
            userId: other, identityKey: old.identityKey, keyEpoch: 1, counter: 1, manifestHash: Data(repeating: 3, count: 32))))
        await #expect(throws: SyncStop.manifestNotCurrent) {
            try await source().load(userId: other, record: record, device: answering(keys.queueSigning))
        }
        #expect(SyncStop.manifestNotCurrent.explanation == "A key change on this iPhone waits for the server. Open the app to finish it.")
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

    @Test func everyRequestCarriesAFreshChallenge_AsTheServerRequires() async throws {
        defer { folder.remove() }
        _ = try confirmed(phoneId: deviceId)
        let device = answering(keys.queueSigning)
        for _ in 0..<2 {
            _ = try await source().load(userId: userId, record: try keys.pairing(deviceId: deviceId), device: device)
        }
        let sent = device.challenges.withLock { $0 }
        #expect(sent.count == 2 && sent[0] != sent[1])
    }

    @Test func aRefusedKeyListRequestSaysSo_NotThatAnUploadWasRefused() async throws {
        defer { folder.remove() }
        _ = try confirmed(phoneId: deviceId)
        let withoutChallenge = WithoutChallenge(inner: answering(keys.queueSigning))
        await #expect(throws: SyncStop.keyListRefused(400)) {
            try await source().load(userId: userId, record: try keys.pairing(deviceId: deviceId), device: withoutChallenge)
        }
        #expect(SyncStop.keyListRefused(400).explanation.contains("key list"))
        #expect(!SyncStop.keyListRefused(400).explanation.contains("upload (HTTP"))
    }

    @Test func theServersSignedNoManifestStopsTheSync_AndAForgedOneIsRefused() async throws {
        defer { folder.remove() }
        _ = try confirmed(phoneId: deviceId)
        let record = try keys.pairing(deviceId: deviceId)
        await #expect(throws: SyncStop.serverHasNoKeyList) {
            try await source().load(userId: userId, record: record, device: noManifest(signer: keys.queueSigning))
        }
        await #expect(throws: SyncStop.manifestRefused(.badSignature)) {
            try await source().load(userId: userId, record: record, device: noManifest(signer: Curve25519.Signing.PrivateKey()))
        }
        #expect(SyncStop.serverHasNoKeyList.concernsKeys && SyncStop.keyListRefused(400).concernsKeys)
    }

    private func engine(
        record: PairingRecord, device: FakeSyncServer, health: FakeHealthSource, phoneKeys: PhoneSyncKeySource?
    ) throws -> SyncEngine {
        let credentials = InMemoryCredentialStore()
        try credentials.save(try JSONEncoder().encode(record), in: .pairing)
        return SyncEngine(
            store: credentials, device: device, source: health, states: MemoryStateStore(),
            now: { FakeSyncServer.now }, phoneKeys: phoneKeys, wait: { _ in })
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

    private func answering(_ queueSigning: Curve25519.Signing.PrivateKey) -> PhoneManifestDevice {
        PhoneManifestDevice { _ in
            try! JSONSerialization.data(withJSONObject: [
                "manifest": Data([1, 2, 3]).base64EncodedString(),
                "queueSigningKey": queueSigning.publicKey.rawRepresentation.base64EncodedString(),
            ])
        }
    }

    // The server's signed "no manifest" answer to the challenge sent, by `signer`.
    private func noManifest(signer: Curve25519.Signing.PrivateKey) -> PhoneManifestDevice {
        let userId = userId
        let queueSigning = keys.queueSigning
        return PhoneManifestDevice { challenge in
            let issuedAtMs = Int64(Date().timeIntervalSince1970 * 1000)
            let message = try! NoManifestStatement.message(userId: userId, issuedAtMs: issuedAtMs, challenge: challenge)
            return try! JSONSerialization.data(withJSONObject: [
                "manifest": NSNull(), "issuedAtMs": issuedAtMs,
                "signature": try! signer.signature(for: message).base64EncodedString(),
                "queueSigningKey": queueSigning.publicKey.rawRepresentation.base64EncodedString(),
            ])
        }
    }
}

/// `GET /sync/v1/phone-manifest` as the server answers it: 400 unless `?challenge=` holds exactly 32 bytes in base64url
/// without padding; then the body `answer` gives for that challenge. Records the challenges.
private final class PhoneManifestDevice: DeviceRequesting, @unchecked Sendable {
    private let answer: @Sendable (Data) -> Data
    let challenges = Locked<[Data]>([])

    init(answer: @escaping @Sendable (Data) -> Data) {
        self.answer = answer
    }

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        let prefix = "sync/v1/phone-manifest?challenge="
        guard method == "GET", path.hasPrefix(prefix) else {
            throw APIError.status(400)
        }
        let text = String(path.dropFirst(prefix.count))
        guard text.count == 43, let challenge = Base64URL.decode(text), challenge.count == 32, Base64URL.encode(challenge) == text else {
            throw APIError.status(400)
        }
        challenges.withLock { $0.append(challenge) }
        return answer(challenge)
    }

    func send(_ path: String, method: String, body: Data?, atItsTurn: @escaping @Sendable () async throws -> Void) async throws -> Data {
        try await atItsTurn()
        return try await send(path, method: method, body: body)
    }
}

/// Sends the request without its challenge, as the phone did before the fix: the server's 400.
private struct WithoutChallenge: DeviceRequesting {
    let inner: PhoneManifestDevice

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        try await inner.send(String(path.prefix { $0 != "?" }), method: method, body: body)
    }

    func send(_ path: String, method: String, body: Data?, atItsTurn: @escaping @Sendable () async throws -> Void) async throws -> Data {
        try await send(path, method: method, body: body)
    }
}
