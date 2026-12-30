import Foundation
import Testing
@testable import VitalStreamKit

/// The pairing state machine with stubs: no Keychain, camera or network.
@MainActor
struct PairingStoreTests {
    private struct Setup {
        let server = FakeAccountServer()
        let credentials = InMemoryCredentialStore()
        let stubs = StubAuthorizers()
        let store: PairingStore
        let base: URL
        let session: URLSession

        @MainActor
        init() {
            let server = server
            let (session, base) = StubURLProtocol.session { server.answer($0) }
            self.base = base
            self.session = session
            store = PairingStore(
                credentials: credentials, owner: stubs,
                device: DeviceDescription(model: "iPhone18,1", osVersion: "27.0"),
                session: session, now: { PairingFixtures.now }
            )
            store.load()
        }

        var qr: String { PairingFixtures.setupQR(server: base.absoluteString) }
        var recoveryQR: String {
            let fields: [String: Any] = [
                "v": 1, "type": "vs-recovery", "server": base.absoluteString, "account": UUID().uuidString.lowercased(),
                "code": "4eLj5OXm5-jp6uvs7e7v8A", "qsk": PairingFixtures.queueSigning,
            ]
            return String(decoding: try! JSONSerialization.data(withJSONObject: fields), as: UTF8.self)
        }
        var paths: [String] { StubURLProtocol.recorded(for: base).compactMap { $0.url?.path() } }

        /// A store over a pairing already kept on this iPhone, talking to the same stub server.
        @MainActor
        func paired() throws -> (PairingStore, InMemoryCredentialStore) {
            let kept = try PairingFixtures.paired(base, secret: .random())
            let store = PairingStore(
                credentials: kept, owner: stubs, device: DeviceDescription(model: "iPhone18,1", osVersion: "27.0"),
                session: session, now: { PairingFixtures.now })
            store.load()
            return (store, kept)
        }
    }

    private func isConfirming(_ state: PairingState) -> Bool {
        if case .confirmSetup = state { true } else { false }
    }

    private func isPaired(_ state: PairingState) -> Bool {
        if case .paired = state { true } else { false }
    }

    @Test func aPairingCodeOfEarlierVersionsSaysItIsNoLongerUsed_AndSendsNothing() {
        let setup = Setup()
        setup.store.scanned(PairingFixtures.retiredPairingQR(server: setup.base.absoluteString))
        #expect(setup.store.state == .enterServer)
        #expect(setup.store.notice == PairingTexts.pairingCodeRetired)
        setup.store.scanned("nonsense")
        #expect(setup.store.notice == PairingTexts.notACode)
        #expect(setup.paths.isEmpty)
        #expect(setup.credentials.slots.isEmpty)
    }

    @Test func aRetryReusesKeyAndSecret() async throws {
        let setup = Setup()
        setup.server.answers.withLock { $0["/sync/v1/setup/enrol"] = 500 }
        setup.store.scanned(setup.qr)
        await setup.store.confirmSetup()
        #expect(isConfirming(setup.store.state))
        setup.server.answers.withLock { $0 = [:] }
        await setup.store.confirmSetup()
        if case .settingUp = setup.store.state {} else {
            Issue.record("not setting up: \(setup.store.state)")
        }
        let bodies = StubURLProtocol.recorded(for: setup.base).map(\.sentJSON)
        #expect(bodies.count == 2)
        for key in ["publicKey", "secretHash", "code"] {
            #expect(bodies[0][key] as? String == bodies[1][key] as? String)
        }
    }

    @Test func aLostEnrollmentAnswerAsksToUnpairTheUnknownPhone() async {
        let setup = Setup()
        setup.server.answers.withLock { $0["/sync/v1/setup/enrol"] = 500 }
        setup.store.scanned(setup.qr)
        await setup.store.confirmSetup()
        let reopened = PairingStore(
            credentials: setup.credentials, owner: setup.stubs,
            device: DeviceDescription(model: "m", osVersion: "o")
        )
        reopened.load()
        #expect(reopened.notice == PairingTexts.unknownPhone)
        await setup.store.cancel()
        #expect(setup.store.notice == PairingTexts.unknownPhone)
    }

    @Test(arguments: [403, 409])
    func aRefusedEnrollmentLeavesNothingBehind(_ status: Int) async {
        let setup = Setup()
        setup.server.answers.withLock { $0["/sync/v1/setup/enrol"] = status }
        setup.store.scanned(setup.qr)
        await setup.store.confirmSetup()
        #expect(setup.store.state == .enterServer)
        #expect(setup.store.notice != nil)
        #expect(setup.credentials.slots.isEmpty)
    }

    @Test func aScannedRecoveryCodeSendsNothingUntilConfirmed_AndARefusedCodeStartsOver() async throws {
        let setup = Setup()
        setup.store.scanned(setup.recoveryQR)
        guard case .confirmRecovery(let proposal) = setup.store.state else {
            Issue.record("not asking: \(setup.store.state)")
            return
        }
        #expect(proposal.host == setup.base.host())
        #expect(setup.paths.isEmpty)
        setup.server.answers.withLock { $0["/sync/v1/recovery/enrol"] = 403 }
        await setup.store.confirmRecovery()
        #expect(setup.store.state == .enterServer)
        #expect(setup.store.notice == PairingTexts.recoveryEnrollment(.codeRefused).text)
        #expect(try setup.credentials.read(.pairing) == nil)
        setup.store.scanned(setup.recoveryQR)
        await setup.store.cancel()
        #expect(setup.store.state == .enterServer)
    }

    @Test func aRecoveryCodeMakesThisPhoneTheRecoveryDevice_AndItStaysOneAfterARestart() async throws {
        let setup = Setup()
        setup.store.scanned(setup.recoveryQR)
        await setup.store.confirmRecovery()
        guard case .recovering(let record) = setup.store.state else {
            Issue.record("not recovering: \(setup.store.state)")
            return
        }
        #expect(record.deviceId == setup.server.deviceId && record.isRecoveryDevice)
        // What the QR named is kept for the sync after the recovery.
        #expect(record.accountId != nil)
        #expect(record.queueSigningKeyFingerprint == Data(repeating: 0xcd, count: 32))
        let request = try #require(StubURLProtocol.recorded(for: setup.base).last)
        #expect(request.url?.path() == "/sync/v1/recovery/enrol")
        #expect(Set(request.sentJSON.keys) == ["code", "model", "osVersion", "publicKey", "secretHash"])
        #expect(try setup.credentials.read(.deviceSecret) != nil)

        let again = PairingStore(
            credentials: setup.credentials, owner: setup.stubs,
            device: DeviceDescription(model: "iPhone18,1", osVersion: "27.0"), now: { PairingFixtures.now })
        again.load()
        #expect(again.state == .recovering(record))
        #expect(again.leaveRecovery { _ in .nothingSent })
        #expect(again.state == .enterServer)
        #expect(try setup.credentials.read(.pairing) == nil)
    }

    @Test func aSecondRecoveryDeviceIsRefusedWithWhatToDo() async throws {
        let setup = Setup()
        setup.server.answers.withLock { $0["/sync/v1/recovery/enrol"] = 409 }
        setup.store.scanned(setup.recoveryQR)
        await setup.store.confirmRecovery()
        #expect(setup.store.notice == PairingTexts.recoveryEnrollment(.tooManyDevices).text)
        #expect(try setup.credentials.read(.pairing) == nil)
    }

    @Test func anUnreadableStoreIsNotTakenForUnpaired() throws {
        let setup = Setup()
        setup.store.scanned("nonsense")
        #expect(setup.store.state == .enterServer)
        let credentials = try PairingFixtures.paired(setup.base, secret: .random())
        let store = PairingStore(
            credentials: credentials, owner: setup.stubs,
            device: DeviceDescription(model: "m", osVersion: "o")
        )
        credentials.fail(true)
        store.load()
        #expect(store.state == .unavailable)
        credentials.fail(false)
        store.load()
        #expect(isPaired(store.state))
    }

    @Test func changingTheServerNeedsTheOwnerAndUnpairs() async throws {
        let setup = Setup()
        let (store, kept) = try setup.paired()
        setup.stubs.ownerAllows = false
        await store.changeServer()
        #expect(isPaired(store.state))
        #expect(setup.paths.isEmpty)
        setup.stubs.ownerAllows = true
        setup.server.answers.withLock { $0["/sync/v1/device"] = 409 }
        await store.changeServer()
        #expect(isPaired(store.state))
        setup.server.answers.withLock { $0 = [:] }
        await store.changeServer()
        #expect(store.state == .enterServer)
        #expect(store.notice == nil)
        #expect(kept.slots.isEmpty)
    }

    @Test func aServerThatUnpairedThisPhoneSendsItBackToTheStartWithAMessage() throws {
        let setup = Setup()
        let (store, kept) = try setup.paired()
        store.serverUnpairedThisPhone()
        #expect(store.state == .enterServer)
        #expect(store.notice?.contains("unpaired this iPhone") == true)
        #expect(kept.slots.isEmpty)
        store.serverUnpairedThisPhone()
        #expect(store.state == .enterServer)
    }

    @Test func anUnreachableOldServerIsMentioned() async throws {
        let setup = Setup()
        let (store, _) = try setup.paired()
        setup.server.answers.withLock { $0["/sync/v1/device"] = 500 }
        await store.changeServer()
        #expect(store.state == .enterServer)
        #expect(store.notice?.contains("old server") == true)
    }
}
