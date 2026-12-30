import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// The server signs this phone out: keys it handed over are deleted, whichever request learns it. Nothing else deletes any.
@MainActor
struct SignedOutTests {
    private let user = UUID()
    private let folder = SlotFolder()
    private let server = FakeAccountServer()
    private let credentials: InMemoryCredentialStore
    private let store: PairingStore
    private let locked = Locked(false)

    init() throws {
        let server = server
        let (session, base) = StubURLProtocol.session { server.answer($0) }
        credentials = try PairingFixtures.paired(base, secret: .random(), accountId: user)
        let (folder, locked) = (folder, locked)
        store = PairingStore(
            credentials: credentials, owner: StubAuthorizers(), device: DeviceDescription(model: "m", osVersion: "o"),
            session: session,
            phoneKeys: PhoneKeysPlace(folder: folder.url) {
                guard !locked.withLock({ $0 }) else {
                    throw PhoneManifestSigningError.slotKeyUnavailable
                }
                return try folder.store()
            })
        store.load()
        try SlotFolder.startNewAccount(try folder.store(), user)
        let keys = PhoneRootKeyStore(folder: folder.url, sealer: .software(folder.key))
        try keys.store(try PhoneMovePlan.genesis(userId: user, phoneId: UUID()))
        _ = try folder.store().parked().add(ParkedRecovery(
            parkedAtMs: 0, generation: 0, accountId: user, credentials: nil, slot: nil,
            keys: try Data(contentsOf: folder.url.appendingPathComponent(PhoneRootKeyStore.fileName(user)))))
    }

    private func handOver(keyEpoch: Int64 = 1) throws {
        try PhoneKeyRetirement.markHandedOver(user, keyEpoch: keyEpoch, folder: folder.url)
    }

    /// Whether the account's keys are here, the active and the set-aside ones; a slot, archived or not, is no key.
    private func keys() throws -> (active: Bool, setAside: Bool) {
        (PhoneRootKeyStore.holdsKeys(folder: folder.url, userId: user), try !ParkedRecoveries.ids(folder.url).isEmpty)
    }

    private func hasSlot() throws -> Bool {
        try SlotFiles.exists(try folder.store().file(user))
    }

    private func isPaired() -> Bool {
        if case .paired = store.state { true } else { false }
    }

    /// A request as a sync makes it.
    private func sync() async throws {
        do {
            try await store.deviceSession.send("sync/v1/batches", method: "POST", body: Data())
        } catch {
            throw SyncErrors.stop(for: error)
        }
    }

    @Test(arguments: [401, 403, 404, 500])
    func aSyncDeletesHandedOverKeysOnlyAfterA401(_ status: Int) async throws {
        defer { folder.remove() }
        try handOver()
        server.answers.withLock { $0["/sync/v1/batches"] = status }
        await #expect(throws: SyncStop.self) { try await sync() }
        #expect(try keys() == (status != 401, status != 401))
        #expect(isPaired())
        #expect(store.setAside.isEmpty)
    }

    @Test func aSyncsA401WithoutAHandoverChangesNothing_AlsoWithNewerKeys() async throws {
        defer { folder.remove() }
        server.answers.withLock { $0["/sync/v1/batches"] = 401 }
        await #expect(throws: SyncStop.unpaired) { try await sync() }
        #expect(try keys() == (true, true))
        // An abandoned handover of older keys.
        try handOver(keyEpoch: 0)
        await #expect(throws: SyncStop.unpaired) { try await sync() }
        #expect(try keys() == (true, true))
        #expect(try hasSlot())
    }

    @Test(arguments: [(401, true), (401, false), (204, true), (404, true)])
    func changingTheServerDeletesOnlyHandedOverKeysOfASignedOutPhone(_ status: Int, _ handedOver: Bool) async throws {
        defer { folder.remove() }
        if handedOver {
            try handOver()
        }
        server.answers.withLock { $0["/sync/v1/device"] = status }
        await store.changeServer()
        let deletes = status == 401 && handedOver
        #expect(store.state == .enterServer && credentials.slots.isEmpty)
        #expect(try keys() == (!deletes, !deletes))
        #expect(try !hasSlot())
    }

    @Test func whileTheOwnerLeavesAnotherRequestsA401DeletesNothing() async throws {
        defer { folder.remove() }
        guard case .paired(let record) = store.state else {
            Issue.record("not paired")
            return
        }
        try handOver()
        store.leavingDevice = record.deviceId
        store.serverSignedOut(record)
        #expect(try keys() == (true, true))
    }

    @Test func weakerSignsEndThePairingAndDeleteNoKeys() async throws {
        defer { folder.remove() }
        try handOver()
        // What the notices screen does after a bare "unauthorized" or "not paired".
        store.serverUnpairedThisPhone()
        #expect(store.state == .enterServer)
        #expect(try keys() == (true, true))
        #expect(try !hasSlot())
    }

    @Test func aRecoveryDeviceThatIsRefusedKeepsEverything() async throws {
        defer { folder.remove() }
        let recovering = PairingRecord(
            server: ServerAddress("https://vitalstream.test")!, deviceId: UUID(), identityKeyFingerprint: Data(),
            queueSigningKeyFingerprint: Data([7]), pairedAt: PairingFixtures.now, accountId: user, awaitsRecovery: true)
        try handOver()
        store.serverSignedOut(recovering)
        #expect(try keys() == (true, true))
    }

    @Test func aLockedKeyStoreLeavesTheRestDue_AndTheNextLaunchDeletesIt() async throws {
        defer { folder.remove() }
        try handOver()
        server.answers.withLock { $0["/sync/v1/device"] = 401 }
        locked.withLock { $0 = true }
        await store.changeServer()
        #expect(store.state == .enterServer && credentials.slots.isEmpty)
        // The key file needs no opening; the sealed entry does.
        #expect(try keys() == (false, true))
        #expect(PhoneKeyRetirement.isDue(user, in: folder.url))

        try PhoneKeyRetirement.finishDue(slots: try folder.store())
        #expect(try keys() == (false, false))
        #expect(!PhoneKeyRetirement.isDue(user, in: folder.url))
    }

    // MARK: The note of a handover

    private struct Asked: DeviceRequesting {
        let answer: @Sendable () async throws -> Data

        func send(_ path: String, method: String, body: Data?) async throws -> Data {
            try await answer()
        }
    }

    private func send(
        note: (@Sendable (UUID, Int64, URL) throws -> Void)? = nil, _ answer: @escaping @Sendable () async throws -> Data
    ) async throws {
        let offer = PhoneHandoffSession(server: "https://vitalstream.test", accountId: user, deviceId: UUID()).offer
        let sender = PhoneHandoffSender(device: Asked(answer: answer), userId: user)
        let upload = Curve25519.Signing.PrivateKey()
        if let note {
            _ = try await sender.send(offer, upload: upload, keyEpoch: 1, folder: folder.url, now: PairingFixtures.now, note: note)
        } else {
            _ = try await sender.send(offer, upload: upload, keyEpoch: 1, folder: folder.url, now: PairingFixtures.now)
        }
    }

    /// The server then answers a sync with 401.
    private func signOut() async throws {
        server.answers.withLock { $0["/sync/v1/batches"] = 401 }
        await #expect(throws: SyncStop.unpaired) { try await sync() }
    }

    @Test func aHandoverTheServerTookIsNoted_AndTheKeysGoWithTheSignOut() async throws {
        defer { folder.remove() }
        try await send { Data() }
        try await signOut()
        #expect(try keys() == (false, false))
    }

    @Test func anAppKilledDuringTheSendHasNotedNothing_SoTheKeysStay() async throws {
        defer { folder.remove() }
        let atSend = Locked<KeptState?>(nil)
        let (url, credentials) = (folder.url, credentials)
        try await send {
            let state = try KeptState.read(url, credentials)
            atSend.withLock { $0 = state }
            return Data()
        }
        // What the phone kept when the request went out.
        try #require(atSend.withLock { $0 }).restore(url, credentials)
        try await signOut()
        #expect(try keys() == (true, true))
    }

    @Test(arguments: [URLError.Code.timedOut, .networkConnectionLost, .notConnectedToInternet])
    func aHandoverWithoutAClearYesIsNotNoted_SoTheKeysStay(_ code: URLError.Code) async throws {
        defer { folder.remove() }
        await #expect(throws: (any Error).self) { try await send { throw URLError(code) } }
        try await signOut()
        #expect(try keys() == (true, true))
    }

    @Test func aNoteThatCannotBeWrittenIsTriedTwice_ThenTheKeysStayAndTheOwnerHearsIt() async throws {
        defer { folder.remove() }
        let tries = Locked(0)
        await #expect(throws: PhoneHandoffError.notNoted) {
            try await send(note: { _, _, _ in
                tries.withLock { $0 += 1 }
                throw POSIXError(.ENOSPC)
            }) { Data() }
        }
        #expect(tries.withLock { $0 } == 2)
        try await signOut()
        #expect(try keys() == (true, true))
        // "Check" does not claim that they were deleted.
        let sender = PhoneHandoffSender(device: Asked { throw DeviceSessionError.unpaired }, userId: user)
        await #expect(throws: PhoneHandoffError.keysKept) { _ = try await sender.settle(slots: try folder.store()) }
        #expect(try keys() == (true, true))
    }
}
