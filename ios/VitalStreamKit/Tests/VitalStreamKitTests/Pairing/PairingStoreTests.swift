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

        @MainActor
        init() {
            let server = server
            let (session, base) = StubURLProtocol.session { server.answer($0) }
            self.base = base
            store = PairingStore(
                credentials: credentials, apple: stubs, passkeys: stubs, owner: stubs,
                device: DeviceDescription(model: "iPhone18,1", osVersion: "27.0"),
                session: session, now: { PairingFixtures.now }
            )
            store.load()
        }

        var qr: String { PairingFixtures.offerJSON(server: base.absoluteString) }
        var paths: [String] { StubURLProtocol.recorded(for: base).compactMap { $0.url?.path() } }
    }

    private func isConfirming(_ state: PairingState) -> Bool {
        if case .confirmPairing = state { true } else { false }
    }

    private func isPaired(_ state: PairingState) -> Bool {
        if case .paired = state { true } else { false }
    }

    @Test func aScannedCodeSendsNothingUntilConfirmedThenPins() async throws {
        let setup = Setup()
        setup.store.scanned(setup.qr)
        #expect(isConfirming(setup.store.state))
        #expect(setup.paths.isEmpty)
        await setup.store.confirmPairing()
        guard case .paired(let record) = setup.store.state else {
            Issue.record("not paired")
            return
        }
        #expect(record.deviceId == setup.server.deviceId)
        #expect(record.identityKeyFingerprint == Data(repeating: 0xab, count: 32))
        #expect(setup.credentials.slots == [.deviceKey, .deviceSecret, .pairing])
        let sent = try #require(StubURLProtocol.recorded(for: setup.base).first).sentJSON
        #expect((sent["publicKey"] as? String).flatMap { Data(base64Encoded: $0) }?.count == 32)
        #expect(setup.credentials.saves == [.deviceKey, .deviceSecret, .enrollment, .pairing])
    }

    @Test func aRetryReusesKeyAndSecret() async throws {
        let setup = Setup()
        setup.server.answers.withLock { $0["/sync/v1/devices"] = 500 }
        setup.store.scanned(setup.qr)
        await setup.store.confirmPairing()
        #expect(isConfirming(setup.store.state))
        setup.server.answers.withLock { $0 = [:] }
        await setup.store.confirmPairing()
        #expect(isPaired(setup.store.state))
        let bodies = StubURLProtocol.recorded(for: setup.base).map(\.sentJSON)
        #expect(bodies.count == 2)
        for key in ["publicKey", "secretHash", "code"] {
            #expect(bodies[0][key] as? String == bodies[1][key] as? String)
        }
    }

    @Test func aLostEnrollmentAnswerAsksToUnpairTheUnknownPhone() async {
        let setup = Setup()
        setup.server.answers.withLock { $0["/sync/v1/devices"] = 500 }
        setup.store.scanned(setup.qr)
        await setup.store.confirmPairing()
        #expect(setup.store.notice?.contains(PairingTexts.unknownPhone) == true)
        let reopened = PairingStore(
            credentials: setup.credentials, apple: setup.stubs, passkeys: setup.stubs, owner: setup.stubs,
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
        setup.server.answers.withLock { $0["/sync/v1/devices"] = status }
        setup.store.scanned(setup.qr)
        await setup.store.confirmPairing()
        #expect(setup.store.state == .enterServer)
        #expect(setup.store.notice != nil)
        #expect(setup.credentials.slots.isEmpty)
    }

    @Test func aPairingCodeForAnotherServerThanTheChosenOneSaysSo_AndTheCodeWins() async throws {
        let setup = Setup()
        let chosen = try #require(ServerAddress("https://vitalstream.example"))
        setup.store.scanned(setup.qr, chosen: chosen)
        guard case .confirmPairing(let proposal) = setup.store.state else {
            Issue.record("not confirming: \(setup.store.state)")
            return
        }
        #expect(proposal.mismatch?.code == setup.base.host())
        #expect(proposal.mismatch?.chosen == "vitalstream.example")
        await setup.store.confirmPairing()
        guard case .paired(let record) = setup.store.state else {
            Issue.record("not paired")
            return
        }
        #expect(record.server == ServerAddress(setup.base.absoluteString))
    }

    @Test func failuresStayOnTheirScreen() async {
        let setup = Setup()
        let address = ServerAddress(setup.base.absoluteString)!
        setup.store.enterServer("http://a.test")
        #expect(setup.store.state == .enterServer)
        setup.store.enterServer(setup.base.absoluteString)
        #expect(setup.store.state == .confirmServer(address))
        await setup.store.signInWithApple()
        #expect(setup.paths.isEmpty)
        setup.store.confirmServer()
        setup.stubs.appleError = .cancelled
        await setup.store.signInWithApple()
        #expect(setup.store.state == .signIn(address))
        #expect(setup.store.notice == nil)
        setup.stubs.appleError = nil
        setup.server.answers.withLock { $0["/account/recovery-device"] = 404 }
        await setup.store.signInWithPasskey()
        #expect(setup.store.state == .signIn(address))
        #expect(setup.store.notice == LoginError.keysNotOnAPhone.message)
        #expect(!setup.paths.contains("/sync/v1/devices"))
        await setup.store.cancel()
        #expect(setup.store.state == .enterServer)
        #expect(setup.paths.last == "/auth/logout")
    }

    @Test func thePasskeySignInMakesThisPhoneTheRecoveryDevice_AndItStaysOneAfterARestart() async throws {
        let setup = Setup()
        setup.store.enterServer(setup.base.absoluteString)
        setup.store.confirmServer()
        await setup.store.signInWithPasskey()
        guard case .recovering(let record) = setup.store.state else {
            Issue.record("not recovering: \(setup.store.state)")
            return
        }
        #expect(record.deviceId == setup.server.deviceId && record.isRecoveryDevice)
        #expect(setup.paths.contains("/account/recovery-device"))
        #expect(try setup.credentials.read(.deviceSecret) != nil)

        let again = PairingStore(
            credentials: setup.credentials, apple: setup.stubs, passkeys: setup.stubs, owner: setup.stubs,
            device: DeviceDescription(model: "iPhone18,1", osVersion: "27.0"), now: { PairingFixtures.now })
        again.load()
        #expect(again.state == .recovering(record))
        again.endRecovery()
        #expect(again.state == .enterServer)
        #expect(try setup.credentials.read(.pairing) == nil)
    }

    @Test func aSecondRecoveryDeviceIsRefusedWithWhatToDo() async throws {
        let setup = Setup()
        setup.server.answers.withLock { $0["/account/recovery-device"] = 409 }
        setup.store.enterServer(setup.base.absoluteString)
        setup.store.confirmServer()
        await setup.store.signInWithPasskey()
        #expect(setup.store.notice == LoginError.recoveryDeviceInUse.message)
        #expect(try setup.credentials.read(.pairing) == nil)
    }

    @Test func anUnreadableStoreIsNotTakenForUnpaired() throws {
        let setup = Setup()
        setup.store.scanned("nonsense")
        #expect(setup.store.state == .enterServer)
        let credentials = try PairingFixtures.paired(setup.base, secret: .random())
        let store = PairingStore(
            credentials: credentials, apple: setup.stubs, passkeys: setup.stubs, owner: setup.stubs,
            device: DeviceDescription(model: "m", osVersion: "o")
        )
        credentials.fail(true)
        store.load()
        #expect(store.state == .unavailable)
        credentials.fail(false)
        store.load()
        #expect(isPaired(store.state))
    }

    @Test func changingTheServerNeedsTheOwnerAndUnpairs() async {
        let setup = Setup()
        setup.store.scanned(setup.qr)
        await setup.store.confirmPairing()
        setup.stubs.ownerAllows = false
        await setup.store.changeServer()
        #expect(isPaired(setup.store.state))
        #expect(setup.paths.count == 1)
        setup.stubs.ownerAllows = true
        setup.server.answers.withLock { $0["/sync/v1/device"] = 409 }
        await setup.store.changeServer()
        #expect(isPaired(setup.store.state))
        setup.server.answers.withLock { $0 = [:] }
        await setup.store.changeServer()
        #expect(setup.store.state == .enterServer)
        #expect(setup.store.notice == nil)
        #expect(setup.credentials.slots.isEmpty)
    }

    @Test func aServerThatUnpairedThisPhoneSendsItBackToTheStartWithAMessage() async {
        let setup = Setup()
        setup.store.scanned(setup.qr)
        await setup.store.confirmPairing()
        setup.store.serverUnpairedThisPhone()
        #expect(setup.store.state == .enterServer)
        #expect(setup.store.notice?.contains("unpaired this iPhone") == true)
        #expect(setup.credentials.slots.isEmpty)
        setup.store.serverUnpairedThisPhone()
        #expect(setup.store.state == .enterServer)
    }

    @Test func anUnreachableOldServerIsMentioned() async {
        let setup = Setup()
        setup.store.scanned(setup.qr)
        await setup.store.confirmPairing()
        setup.server.answers.withLock { $0["/sync/v1/device"] = 500 }
        await setup.store.changeServer()
        #expect(setup.store.state == .enterServer)
        #expect(setup.store.notice?.contains("old server") == true)
    }
}
