import Foundation
import Testing
@testable import VitalStreamKit

/// The two-phase rotation against the server's rules, including lost requests and lost answers.
struct DeviceSessionTests {
    private struct Setup {
        let server: RotatingServer
        let store: InMemoryCredentialStore
        let session: DeviceSession
        let base: URL
    }

    private func setup() throws -> Setup {
        let secret = DeviceSecret.random()
        let server = RotatingServer(secret: secret.bytes)
        let (urlSession, base) = StubURLProtocol.session { server.answer($0) }
        let store = try PairingFixtures.paired(base, secret: secret)
        return Setup(server: server, store: store, session: DeviceSession(store: store, session: urlSession), base: base)
    }

    private func call(_ setup: Setup) async throws {
        try await setup.session.send("sync/v1/notices", method: "GET")
    }

    @Test func storesThePendingSecretThenPromotesItOnItsFirstUse() async throws {
        let setup = try setup()
        let first = try setup.store.read(.deviceSecret)
        try await call(setup)
        let pending = try #require(try setup.store.read(.pendingSecret))
        #expect(setup.server.state.withLock { $0.pending } == DeviceSecret(bytes: pending)?.hash)
        #expect(try setup.store.read(.deviceSecret) == first)
        try await call(setup)
        #expect(try setup.store.read(.deviceSecret) == pending)
        #expect(try setup.store.read(.pendingSecret) == nil)
    }

    @Test func aLostRequestRetriesWithTheSameHash() async throws {
        let setup = try setup()
        setup.server.state.withLock { $0.dropRequests = 1 }
        await #expect(throws: APIError.status(500)) { try await call(setup) }
        let pending = try setup.store.read(.pendingSecret)
        try await call(setup)
        #expect(try setup.store.read(.pendingSecret) == pending)
        #expect(setup.server.state.withLock { $0.proposals } == [DeviceSecret(bytes: pending!)!.hash])
    }

    @Test func anUnacknowledgedPendingSecretIsNotPresented() async throws {
        let setup = try setup()
        let current = try #require(try setup.store.read(.deviceSecret).flatMap(DeviceSecret.init(bytes:)))
        setup.server.state.withLock { $0.loseAnswers = 1 }
        await #expect(throws: APIError.status(500)) { try await call(setup) }
        try await call(setup)
        #expect(setup.server.state.withLock { $0.presented } == [current.hash, current.hash])
        try await call(setup)
        #expect(setup.server.state.withLock { $0.current } != current.hash)
    }

    @Test func aRefusingRateLimitOnThePendingSecretFallsBackToTheCurrentOne() async throws {
        let setup = try setup()
        try await call(setup)
        // The server lost the proposal, and the phone is over the failure limit.
        setup.server.state.withLock { ($0.pending, $0.limitRefusals) = (nil, true) }
        try await call(setup)
        try await call(setup)
        #expect(setup.server.state.withLock { $0.retiredUses } == 0)
        #expect(try setup.store.read(.pendingSecret) == nil)
    }

    @Test func aRateLimitAfterAcceptanceNeverFallsBack() async throws {
        let setup = try setup()
        try await call(setup)
        setup.server.state.withLock { $0.limitAccepted = true }
        for _ in 0..<2 {
            await #expect(throws: APIError.retryLater(after: nil)) { try await call(setup) }
        }
        #expect(setup.server.state.withLock { $0.retiredUses } == 0)
        #expect(setup.server.state.withLock { Set($0.presented.suffix(2)) == [$0.current] })
    }

    @Test func lostAnswersNeverMakeThePhonePresentARetiredSecret() async throws {
        let setup = try setup()
        for round in 0..<12 {
            setup.server.state.withLock { $0.loseAnswers = round % 3 == 0 ? 1 : 0 }
            _ = try? await call(setup)
        }
        try await call(setup)
        #expect(setup.server.state.withLock { $0.retiredUses } == 0)
    }

    @Test func concurrentRequestsProposeOneHash() async throws {
        let setup = try setup()
        try await withThrowingTaskGroup(of: Void.self) { group in
            for _ in 0..<8 {
                group.addTask { try await call(setup) }
            }
            try await group.waitForAll()
        }
        #expect(setup.server.state.withLock { $0.retiredUses } == 0)
    }

    @Test func nothingIsSentWhenThePendingSecretCannotBeStored() async throws {
        let setup = try setup()
        setup.store.fail(true)
        await #expect(throws: CredentialStoreError.self) { try await call(setup) }
        #expect(StubURLProtocol.recorded(for: setup.base).isEmpty)
    }

    @Test func refusalsAreNamed() async throws {
        let revoked = try setup()
        revoked.server.state.withLock { $0.revoked = true }
        await #expect(throws: DeviceSessionError.unpaired) { try await call(revoked) }
        let conflicting = try setup()
        conflicting.server.state.withLock { $0.pending = Data(count: 32) }
        await #expect(throws: DeviceSessionError.conflict) { try await call(conflicting) }
        let empty = DeviceSession(store: InMemoryCredentialStore())
        await #expect(throws: DeviceSessionError.notPaired) {
            try await empty.send("sync/v1/notices", method: "GET")
        }
    }

    @Test func anEndpointsOwnRefusal_IsReadOnlyByACallerThatAsks_OnBothSecrets() async throws {
        let setup = try setup()
        setup.server.state.withLock { $0.endpointRefusal = Data(#"{"reason":"Rollback"}"#.utf8) }
        let refusal = DeviceEndpointRefusal(reason: "Rollback")
        // The current secret, proposing the next one.
        await #expect(throws: refusal) { try await setup.session.sendReadingRefusal("sync/v1/phone-manifest", method: "POST", body: nil) }
        await #expect(throws: DeviceSessionError.conflict) { try await call(setup) }
        try setup.store.save(try #require(setup.server.state.withLock { $0.pending }), in: .pendingAcknowledged)
        // The acknowledged pending secret.
        await #expect(throws: refusal) { try await setup.session.sendReadingRefusal("sync/v1/phone-manifest", method: "POST", body: nil) }
    }

    @Test func aRefusalIsReadWhenTheSendAlsoChecksAtItsTurn() async throws {
        let setup = try setup()
        setup.server.state.withLock { $0.endpointRefusal = Data(#"{"reason":"too_many"}"#.utf8) }
        let asked = Locked(0)
        await #expect(throws: DeviceEndpointRefusal(reason: "too_many")) {
            try await setup.session.sendReadingRefusal("sync/v1/browser-grants", method: "POST", body: nil) {
                asked.withLock { $0 += 1 }
            }
        }
        #expect(asked.withLock { $0 } == 1)
    }

    @Test func aConflictWithoutAReason_IsTheSessionsConflict_EvenForACallerThatReadsRefusals() async throws {
        let setup = try setup()
        setup.server.state.withLock { $0.pending = Data(count: 32) }
        await #expect(throws: DeviceSessionError.conflict) {
            try await setup.session.sendReadingRefusal("sync/v1/phone-manifest", method: "POST", body: nil)
        }
    }

    @Test func aRequestInFlightDuringAnUnpairingWritesNothingBack() async throws {
        let secret = DeviceSecret.random()
        let server = RotatingServer(secret: secret.bytes)
        let box = Locked<InMemoryCredentialStore?>(nil)
        let (urlSession, base) = StubURLProtocol.session { request in
            // The person unpairs while the request is on its way.
            try? box.withLock { $0 }?.wipe()
            return server.answer(request)
        }
        let store = try PairingFixtures.paired(base, secret: secret)
        box.withLock { $0 = store }
        let session = DeviceSession(store: store, session: urlSession)
        await #expect(throws: DeviceSessionError.notPaired) { try await session.send("sync/v1/notices", method: "GET") }
        for slot in [CredentialSlot.deviceSecret, .pendingSecret, .pendingAcknowledged, .pairing, .deviceKey] {
            #expect(try store.read(slot) == nil)
        }
    }

    @Test func aRequestBoundToAnOldPairingNeverGoesToTheNewOne() async throws {
        let setup = try setup()
        let bytes = try #require(try setup.store.read(.pairing))
        let record = try JSONDecoder().decode(PairingRecord.self, from: bytes)
        let replacement = try PairingFixtures.paired(setup.base, secret: .random())
        try setup.store.save(try #require(try replacement.read(.pairing)), in: .pairing)
        let request = DeviceRequest(path: "sync/v1/browser-grants", method: "POST", body: Data([1]), pairing: record)
        await #expect(throws: DeviceSessionError.notPaired) { try await setup.session.send(request, atItsTurn: {}) }
        #expect(StubURLProtocol.recorded(for: setup.base).isEmpty)
    }
}
