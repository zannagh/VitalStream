import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// A phone that recovered the account, or took its keys over from the old phone, is an ordinary phone afterwards: paired
/// after a restart too, and its sync reads the keys of its own manifest. One whose recovery waits, was cancelled or was
/// overtaken stays the recovery device.
@MainActor
struct RecoveredPhoneSyncTests {
    private let kit = RecoveredPhoneKit()

    @Test func aRecoveredPhoneIsPairedAndSyncsUnderItsOwnManifest() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let record = try kit.enrolled()
        let manifest = try await kit.requestRecovery(held, server: server, record: record)

        // While it waits it stays the recovery device, and its sync has no keys to use.
        server.serve(manifest, queueSigning: kit.queueSigning)
        #expect(try await kit.finish(server) == .recovering(record))
        await #expect(throws: SyncStop.notAllowed) { _ = try await kit.syncKeys(server) }

        server.head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
        guard case .paired(let paired) = try await kit.finish(server) else {
            Issue.record("still the recovery device")
            return
        }
        #expect(paired.deviceId == record.deviceId && paired.accountId == FakeSyncServer.userId)
        #expect(!paired.isRecoveryDevice && !paired.isSettingUp)
        #expect(kit.restarted().state == .paired(paired))
        let keys = try await kit.syncKeys(server)
        #expect(keys.manifest.userId == FakeSyncServer.userId)
        #expect(keys.manifest.keyEpoch == held.plan.manifest.keyEpoch + 1)
    }

    @Test func aPhoneThatTookTheKeysOverIsPairedAndSyncsUnderItsOwnManifest() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let handoff = FakeHandoffServer(answer: try kit.sealAnswer(held))
        let manifest = try await kit.takeOver(held, server: handoff, record: record)

        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        server.serve(manifest, queueSigning: kit.queueSigning)
        guard case .paired(let paired) = try await kit.finish(server) else {
            Issue.record("still the recovery device")
            return
        }
        #expect(kit.restarted().state == .paired(paired))
        #expect(try await kit.syncKeys(server).manifest.keyEpoch == held.plan.manifest.keyEpoch + 1)
    }

    @Test func aCancelledOrOvertakenRecoveryStaysTheRecoveryDevice() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let record = try kit.enrolled()
        _ = try await kit.requestRecovery(held, server: server, record: record)

        // The server names another manifest: the old phone signed one meanwhile.
        server.head.withLock { $0 = Data(SHA256.hash(data: held.signed)) }
        #expect(try await kit.finish(server) == .recovering(record))

        _ = try await PhoneRecoveryFlow(device: server).cancel(
            FakeSyncServer.userId, phoneId: record.deviceId, in: try kit.folder.store(), now: FakeSyncServer.now)
        #expect(try await kit.finish(server) == .recovering(record))
        #expect(kit.restarted().state == .recovering(record))
    }

    @Test func aCancelledChangeTheServerCarriedOutAfterAllIsTakenBack_AlsoAfterANewerAttempt() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let record = try kit.enrolled()
        let manifest = try await kit.requestRecovery(held, server: server, record: record)
        _ = try await PhoneRecoveryFlow(device: server).cancel(record, in: try kit.folder.store(), now: FakeSyncServer.now)
        // The newer attempt has other keys, so the first one's are archived too.
        let newer = try await kit.requestRecovery(held, server: server, record: record)
        #expect(newer != manifest)

        server.head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
        server.serve(manifest, queueSigning: kit.queueSigning)
        guard case .paired = try await kit.finish(server) else {
            Issue.record("still the recovery device")
            return
        }
        let identity = try SignedPhoneManifest(parsing: manifest).manifest.identityKey
        let keys = try PhoneRootKeyStore(folder: kit.folder.url, sealer: .software(kit.folder.key)).file(FakeSyncServer.userId)
        #expect(keys.seals.contains { $0.target == KeySealContext.identityTarget && $0.publicKey == identity })
        // The newer attempt is not lost either.
        #expect(try kit.folder.store().archived(FakeSyncServer.userId).contains { $0?.unconfirmed == [newer] })
        _ = try await kit.syncKeys(server)
    }

    @Test func aCrashWhileAnArchivedChangeIsTakenBackIsMadeGood() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let record = try kit.enrolled()
        let manifest = try await kit.requestRecovery(held, server: server, record: record)
        _ = try await PhoneRecoveryFlow(device: server).cancel(record, in: try kit.folder.store(), now: FakeSyncServer.now)
        _ = try await kit.requestRecovery(held, server: server, record: record)
        server.head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
        server.serve(manifest, queueSigning: kit.queueSigning)
        let slots = try kit.folder.store()
        let change = try #require(
            try ArchivedChange.all(FakeSyncServer.userId, phoneId: record.deviceId, in: slots).first { $0.signed == manifest })
        var states: [KeptState] = []
        #expect(try change.activate(in: slots) { states.append(try KeptState.read(kit.folder.url, kit.credentials)) })
        #expect(states.count == 4)
        for state in states {
            try state.restore(kit.folder.url, kit.credentials)
            guard case .paired = try await kit.finish(server) else {
                Issue.record("still the recovery device")
                return
            }
            _ = try await kit.syncKeys(server)
        }
    }

    @Test func anArchivedChangeOlderThanWhatIsConfirmedNowIsNeverTakenBack() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let record = try kit.enrolled()
        let manifest = try await kit.requestRecovery(held, server: server, record: record)
        let slots = try kit.folder.store()
        _ = try await PhoneRecoveryFlow(device: server).cancel(record, in: slots, now: FakeSyncServer.now)
        #expect(try ArchivedChange.all(FakeSyncServer.userId, phoneId: record.deviceId, in: slots).count == 1)

        // The next attempt starts on a newer manifest, with the same counter as the cancelled change or a higher one.
        let counter = try SignedPhoneManifest(parsing: manifest).manifest.counter
        try slots.update(FakeSyncServer.userId) { slot in
            guard case .confirmed(let pin) = slot.base else { return }
            slot = PhoneManifestSlot(base: .confirmed(pin.at(counter: counter)))
        }
        server.head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
        #expect(try await kit.finish(server) == .recovering(record))
    }

    @Test func aPhoneLeftAsTheRecoveryDeviceByAnEarlierVersionHeals_OnlyWhenTheServerServesItsOwnManifest() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let record = try kit.enrolled(byEarlierVersion: true)
        #expect(record.isRecoveryDevice)
        let manifest = try await kit.requestRecovery(held, server: server, record: record)
        server.head.withLock { $0 = Data(SHA256.hash(data: manifest)) }

        // Another manifest than the one this phone signed: nothing is pinned.
        server.serve(held.signed, queueSigning: kit.queueSigning)
        #expect(try await kit.finish(server) == .recovering(record))

        server.serve(manifest, queueSigning: kit.queueSigning)
        guard case .paired(let paired) = try await kit.finish(server) else {
            Issue.record("still the recovery device")
            return
        }
        #expect(paired.accountId == FakeSyncServer.userId)
        #expect(try await kit.syncKeys(server).manifest.userId == FakeSyncServer.userId)

        // From then on the pinned key counts: another one stops the sync.
        server.serve(manifest, queueSigning: Curve25519.Signing.PrivateKey())
        await #expect(throws: SyncStop.queueSigningKeyChanged) { _ = try await kit.syncKeys(server) }
    }

    @Test func theKeyOfTheRecoveryQRCounts_NotTheOneTheServerNamesLater() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let record = try kit.enrolled()
        let manifest = try await kit.requestRecovery(held, server: server, record: record)
        server.head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
        server.serve(manifest, queueSigning: Curve25519.Signing.PrivateKey())
        guard case .paired(let paired) = try await kit.finish(server) else {
            Issue.record("still the recovery device")
            return
        }
        #expect(paired.queueSigningKeyFingerprint == record.queueSigningKeyFingerprint)
        await #expect(throws: SyncStop.queueSigningKeyChanged) { _ = try await kit.syncKeys(server) }
    }

    @Test func aPairingRemovedWhileTheServerIsAskedDoesNotComeBack() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let record = try kit.enrolled()
        let manifest = try await kit.requestRecovery(held, server: server, record: record)
        server.head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
        let store = kit.restarted()
        let device = WhileAsked(inner: server) { _ = await store.leaveRecovery { _ in .nothingSent } }
        try await store.finishRecovery(flow: PhoneRecoveryFlow(device: device), slots: try kit.folder.store())
        #expect(store.state == .enterServer)
        #expect(try kit.credentials.read(.pairing) == nil)
    }
}

/// Runs `first` before each request goes on to `inner`.
private struct WhileAsked: DeviceRequesting {
    let inner: any DeviceRequesting
    let first: @Sendable () async -> Void

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        await first()
        return try await inner.send(path, method: method, body: body)
    }
}

private extension PhoneManifestPin {
    /// The same pin at another counter.
    func at(counter: Int64) -> PhoneManifestPin {
        PhoneManifestPin(
            userId: userId, identityKey: identityKey, keyEpoch: keyEpoch, counter: counter, signedAtMs: signedAtMs,
            manifestHash: manifestHash, phone: phone, groups: groups, listed: listed, grants: grants, recent: recent,
            notBeforeMs: notBeforeMs, usedKeys: usedKeys)
    }
}
