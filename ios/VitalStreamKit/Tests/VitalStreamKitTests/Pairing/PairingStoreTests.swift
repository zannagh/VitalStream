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
                credentials: credentials, owner: stubs,
                device: DeviceDescription(model: "iPhone18,1", osVersion: "27.0"),
                session: session, now: { PairingFixtures.now }
            )
            store.load()
        }

        var qr: String { PairingFixtures.offerJSON(server: base.absoluteString) }
        var recoveryQR: String {
            let fields: [String: Any] = [
                "v": 1, "type": "vs-recovery", "server": base.absoluteString, "account": UUID().uuidString.lowercased(),
                "code": "4eLj5OXm5-jp6uvs7e7v8A", "qsk": PairingFixtures.queueSigning,
            ]
            return String(decoding: try! JSONSerialization.data(withJSONObject: fields), as: UTF8.self)
        }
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
        let request = try #require(StubURLProtocol.recorded(for: setup.base).last)
        #expect(request.url?.path() == "/sync/v1/recovery/enrol")
        #expect(Set(request.sentJSON.keys) == ["code", "model", "osVersion", "publicKey", "secretHash"])
        #expect(try setup.credentials.read(.deviceSecret) != nil)

        let again = PairingStore(
            credentials: setup.credentials, owner: setup.stubs,
            device: DeviceDescription(model: "iPhone18,1", osVersion: "27.0"), now: { PairingFixtures.now })
        again.load()
        #expect(again.state == .recovering(record))
        again.endRecovery()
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
