import Foundation
import Testing
@testable import VitalStreamKit

/// The setup QR in the pairing state machine: shown for confirmation first, then the enrolment at the setup endpoint
/// pins only the queue-signing key, and the pairing waits for the setup until its first manifest is stored, also across
/// a restart.
@MainActor
struct PhoneSetupPairingTests {
    private let server = FakeAccountServer()
    private let credentials = InMemoryCredentialStore()
    private let stubs = StubAuthorizers()
    private let session: URLSession
    private let base: URL
    private let account = UUID()

    init() {
        let server = server
        (session, base) = StubURLProtocol.session { server.answer($0) }
    }

    @Test func aScannedSetupCodeSendsNothingUntilConfirmed_ThenEnrolsAtTheSetupEndpoint() async throws {
        let store = makeStore()
        store.scanned(qr())
        guard case .confirmSetup(let proposal) = store.state else {
            Issue.record("not asking")
            return
        }
        #expect(proposal.host == base.host())
        #expect(StubURLProtocol.recorded(for: base).isEmpty)

        await store.confirmSetup()
        guard case .settingUp(let record) = store.state else {
            Issue.record("not setting up: \(store.state)")
            return
        }
        #expect(record.accountId == account)
        #expect(record.isSettingUp && !record.isRecoveryDevice)
        #expect(record.identityKeyFingerprint.isEmpty)
        #expect(record.queueSigningKeyFingerprint == Data(repeating: 0xcd, count: 32))
        #expect(record.deviceId == server.deviceId)
        let request = try #require(StubURLProtocol.recorded(for: base).first)
        #expect(request.url?.path() == "/sync/v1/setup/enrol")
        let sent = request.sentJSON
        #expect(Set(sent.keys) == ["code", "model", "osVersion", "publicKey", "secretHash"])
        #expect(sent["code"] as? String == Self.code)
    }

    @Test func theSetupSurvivesARestart_AndEndsInAPairingThatNamesTheAccount() async throws {
        let store = makeStore()
        store.scanned(qr())
        await store.confirmSetup()

        let restarted = makeStore()
        guard case .settingUp = restarted.state else {
            Issue.record("the setup was lost: \(restarted.state)")
            return
        }
        restarted.setupFinished()
        guard case .paired(let record) = restarted.state else {
            Issue.record("not paired")
            return
        }
        #expect(!record.isSettingUp && record.accountId == account)
        guard case .paired(let again) = makeStore().state else {
            Issue.record("not paired after a restart")
            return
        }
        #expect(again == record)
        let gate = ManifestGate(store: credentials, device: restarted.deviceSession)
        #expect(try gate.pinnedUserId(for: record) == account)
    }

    @Test func aRefusedCodeStartsOver_AndAnAbandonedSetupLeavesNothing() async throws {
        server.answers.withLock { $0["/sync/v1/setup/enrol"] = 403 }
        let store = makeStore()
        store.scanned(qr())
        await store.confirmSetup()
        #expect(store.state == .enterServer)
        #expect(store.notice?.contains("setup page") == true)
        #expect(credentials.slots.isEmpty)

        server.answers.withLock { $0["/sync/v1/setup/enrol"] = nil }
        store.scanned(qr())
        await store.confirmSetup()
        store.abandonSetup()
        #expect(store.state == .enterServer)
        #expect(store.notice == PairingTexts.setupAbandoned)
        #expect(credentials.slots.isEmpty)
    }

    @Test func aChosenServerThatDiffersIsShownOnTheQuestion() async throws {
        let store = makeStore()
        store.scanned(qr(), chosen: ServerAddress("https://health.example.org"))
        guard case .confirmSetup(let proposal) = store.state else {
            Issue.record("not asking")
            return
        }
        #expect(proposal.mismatch?.chosen == "health.example.org")
    }

    private static let code = "wcLDxMXGx8jJysvMzc7P0A"

    private func qr() -> String {
        let fields: [String: Any] = [
            "v": 1, "type": "vs-setup", "server": base.absoluteString, "account": account.uuidString.lowercased(),
            "code": Self.code, "qsk": PairingFixtures.queueSigning,
        ]
        return String(decoding: try! JSONSerialization.data(withJSONObject: fields), as: UTF8.self)
    }

    private func makeStore() -> PairingStore {
        let store = PairingStore(
            credentials: credentials, apple: stubs, passkeys: stubs, owner: stubs,
            device: DeviceDescription(model: "iPhone18,1", osVersion: "27.0"), session: session, now: { PairingFixtures.now })
        store.load()
        return store
    }
}
