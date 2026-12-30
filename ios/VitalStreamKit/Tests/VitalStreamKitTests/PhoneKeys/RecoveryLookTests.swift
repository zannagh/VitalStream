import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// What the recovery screen shows when something fails: a phone that may hold the account's only keys is never offered to
/// give up its pairing (`enterKit`) because a server or the Keychain did not answer, and the next look finishes it.
@MainActor
struct RecoveryLookTests {
    private let kit = RecoveredPhoneKit()

    private func isPaired(_ state: PairingState) -> Bool {
        if case .paired = state { true } else { false }
    }

    @Test func aTakeoverConfirmedHereIsFinishedWithoutAConnection() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        _ = try await kit.takeOver(held, server: FakeHandoffServer(answer: try kit.sealAnswer(held)), record: record)
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        server.down.withLock { $0 = URLError(.notConnectedToInternet) }
        let opened = await kit.open(server)
        #expect(opened.look == .left)
        #expect(isPaired(opened.state))
    }

    nonisolated private static let failures: [(any Error, RecoveryObstacle)] = [
        (URLError(.notConnectedToInternet), .offline), (URLError(.timedOut), .noAnswer), (URLError(.cannotFindHost), .noAnswer),
        (APIError.unvouched, .serverError), (APIError.retryLater(after: 5), .serverError), (APIError.status(404), .serverError),
        (APIError.status(403), .unknownDevice(accessMayHaveEnded: false)),
        (DeviceSessionError.unpaired, .unknownDevice(accessMayHaveEnded: false)),
    ]

    @Test(arguments: failures.indices)
    func whateverTheServerFailsWithIsSaid_AndEverythingIsKept(_ index: Int) async throws {
        let (failure, obstacle) = Self.failures[index]
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let again = RecoveryLook.obstacle(obstacle)

        // Before anything was sent, and while the change waits that the server has carried out already.
        server.down.withLock { $0 = failure }
        #expect(await kit.open(server).look == again)
        server.down.withLock { $0 = nil }
        #expect(await kit.open(server).look == .enterKit)
        let manifest = try await kit.requestRecovery(held, server: server, record: record)
        #expect(await kit.open(server).look == .waiting)
        server.head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
        server.down.withLock { $0 = failure }
        let before = try KeptState.read(kit.folder.url, kit.credentials)
        let offline = await kit.open(server)
        #expect(try KeptState.read(kit.folder.url, kit.credentials) == before)
        #expect(offline.look == again && offline.state == .recovering(record))

        server.down.withLock { $0 = nil }
        #expect(isPaired(await kit.open(server).state))
    }

    @Test func aPairingThatCouldNotBeStoredIsStoredOnTheNextTry() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let manifest = try await kit.requestRecovery(held, server: server, record: record)
        server.head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
        let store = kit.restarted()
        kit.credentials.failSaves(true)
        let look = await store.lookAtRecovery(flow: PhoneRecoveryFlow(device: server)) { try kit.folder.store() }
        #expect(look == .tryAgain(PairingTexts.recoveryStoreUnavailable))
        #expect(store.state == .recovering(record))

        kit.credentials.failSaves(false)
        #expect(await store.lookAtRecovery(flow: PhoneRecoveryFlow(device: server)) { try kit.folder.store() } == .left)
        #expect(isPaired(store.state) && isPaired(kit.restarted().state))
    }

    @Test func aHandoffWhoseReplyWasLostIsFinishedOnceTheServerNamesIt() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let handoff = FakeHandoffServer(answer: try kit.sealAnswer(held))
        handoff.loseReply.withLock { $0 = true }
        let manifest = try await kit.takeOver(held, server: handoff, record: record)
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        server.down.withLock { $0 = URLError(.timedOut) }
        #expect(await kit.open(server).look == .obstacle(.noAnswer))

        server.down.withLock { $0 = nil }
        server.head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
        server.serve(manifest, queueSigning: kit.queueSigning)
        #expect(isPaired(await kit.open(server).state))
        #expect(try await kit.syncKeys(server).manifest.keyEpoch == held.plan.manifest.keyEpoch + 1)
    }

    @Test func aPhoneAnEarlierVersionLeftAfterAHandoffHeals_AndSaysSoWhileTheServerServesAnotherManifest() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled(byEarlierVersion: true)
        let manifest = try await kit.takeOver(held, server: FakeHandoffServer(answer: try kit.sealAnswer(held)), record: record)
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        server.down.withLock { $0 = URLError(.notConnectedToInternet) }
        #expect(await kit.open(server).look == .obstacle(.offline))

        server.down.withLock { $0 = nil }
        server.serve(held.signed, queueSigning: kit.queueSigning)
        #expect(await kit.open(server).look == .tryAgain(PairingTexts.recoveryNotConfirmed))

        server.serve(manifest, queueSigning: kit.queueSigning)
        #expect(isPaired(await kit.open(server).state))
        #expect(try await kit.syncKeys(server).manifest.userId == FakeSyncServer.userId)
    }

    @Test func aCancelAfterTheServerCarriedItOutKeepsTheKeys() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let manifest = try await kit.requestRecovery(held, server: server, record: record)
        server.waits.withLock { $0 = false }
        server.head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
        let cancelled = try await PhoneRecoveryFlow(device: server).cancel(
            record, in: try kit.folder.store(), now: FakeSyncServer.now)
        #expect(cancelled == .carriedOut)
        #expect(isPaired(await kit.open(server).state))
    }

    @Test func afterA401OnlyATapAsksAgain_AfterARestartToo() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        _ = try await kit.requestRecovery(held, server: server, record: record)
        server.down.withLock { $0 = DeviceSessionError.unpaired }
        let unknown = RecoveryLook.obstacle(.unknownDevice(accessMayHaveEnded: false))
        #expect(await kit.open(server, onTap: false).look == unknown)

        // The server would answer again, but nobody tapped.
        server.down.withLock { $0 = nil }
        let asked = server.asked.withLock { $0 }
        let automatic = await kit.open(server, onTap: false)
        #expect(automatic.look == unknown && automatic.state == .recovering(record))
        #expect(server.asked.withLock { $0 } == asked)

        #expect(await kit.open(server, onTap: true).look == .waiting)
        #expect(await kit.open(server, onTap: false).look == .waiting)
    }

    @Test func theWaitForAHandoffStopsAfterA401_AndGoesOnWithoutAnAnswer() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let store = kit.restarted()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let takeover = PhoneHandoffTakeover(
            device: server,
            session: PhoneHandoffSession(server: record.server.origin, accountId: FakeSyncServer.userId, deviceId: record.deviceId))
        server.down.withLock { $0 = URLError(.timedOut) }
        let pauses = Locked(0)
        let handedOver = try await store.waitForHandoff(takeover) {
            pauses.withLock { $0 += 1 }
            server.down.withLock { $0 = DeviceSessionError.unpaired }
        }
        #expect(!handedOver && pauses.withLock { $0 } == 1)
        #expect(store.state == .recovering(record) && kit.memory.isRefused(record.deviceId))
    }

    @Test func theLastAnswerIsKept_AndAnOldPairingSaysItsAccessMayHaveEnded() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        #expect(kit.restarted().recoveryLastAnswer == nil)
        server.down.withLock { $0 = URLError(.timedOut) }
        _ = await kit.open(server)
        #expect(kit.restarted().recoveryLastAnswer == nil)
        server.down.withLock { $0 = nil }
        _ = await kit.open(server)
        #expect(kit.restarted().recoveryLastAnswer == FakeSyncServer.now)
        #expect(kit.memory.lastAnswer(UUID()) == nil)

        let week = record.pairedAt.addingTimeInterval(RecoveryObstacle.recoveryDeviceLifetime)
        #expect(RecoveryObstacle(DeviceSessionError.unpaired, record: record, now: week) == .unknownDevice(accessMayHaveEnded: true))
    }
}
