import Foundation
import Testing
@testable import VitalStreamKit

/// What the pairing state machine does with answers that come late, and what each enrollment failure tells the person.
@MainActor
struct PairingStepTests {
    private let server = FakeAccountServer()
    private let credentials = InMemoryCredentialStore()
    private let stubs = StubAuthorizers()
    private let store: PairingStore
    private let base: URL

    init() {
        let server = server
        let (session, base) = StubURLProtocol.session { server.answer($0) }
        self.base = base
        store = PairingStore(
            credentials: credentials, apple: stubs, passkeys: stubs, owner: stubs,
            device: DeviceDescription(model: "iPhone18,1", osVersion: "27.0"), session: session, now: { PairingFixtures.now })
        store.load()
    }

    @Test func aSignInThatFinishesAfterTheCancelIsDropped_AndItsSessionEnded() async {
        store.enterServer(base.absoluteString)
        store.confirmServer()
        stubs.holdApple = true
        let signingIn = Task { await store.signInWithApple() }
        while !stubs.appleIsUp {
            await Task.yield()
        }
        await store.cancel()
        stubs.releaseApple()
        await signingIn.value
        #expect(store.state == .enterServer)
        #expect(!store.isWorking)
        #expect(store.notice == nil)
        #expect(StubURLProtocol.recorded(for: base).compactMap { $0.url?.path() }.last == "/auth/logout")
    }

    @Test func aRecoveryDeviceAddedAfterTheCancelIsNotKeptOnThePhone() async throws {
        let (entered, release) = (DispatchSemaphore(value: 0), DispatchSemaphore(value: 0))
        server.hold.withLock { $0 = ("/account/recovery-device", entered, release) }
        StubURLProtocol.answerOffThread(base)
        store.enterServer(base.absoluteString)
        store.confirmServer()
        await store.signInWithPasskey()
        let adding = Task { await store.becomeRecoveryDevice() }
        // The server's handler now holds the answer.
        await withCheckedContinuation { reached in
            DispatchQueue.global().async {
                entered.wait()
                reached.resume()
            }
        }
        await store.cancel()
        release.signal()
        await adding.value
        #expect(store.state == .enterServer)
        #expect(try credentials.read(.pairing) == nil)
        #expect(try credentials.read(.deviceSecret) == nil)
    }

    @Test func aPairingMadeWhileTheRecoveryDeviceWasBeingAddedIsKept() async throws {
        let (entered, release) = (DispatchSemaphore(value: 0), DispatchSemaphore(value: 0))
        server.hold.withLock { $0 = ("/account/recovery-device", entered, release) }
        StubURLProtocol.answerOffThread(base)
        store.enterServer(base.absoluteString)
        store.confirmServer()
        await store.signInWithPasskey()
        let adding = Task { await store.becomeRecoveryDevice() }
        await withCheckedContinuation { reached in
            DispatchQueue.global().async {
                entered.wait()
                reached.resume()
            }
        }
        await store.cancel()
        store.scanned(PairingFixtures.offerJSON(server: base.absoluteString))
        await store.confirmPairing()
        guard case .paired(let paired) = store.state else {
            Issue.record("not paired: \(store.state)")
            release.signal()
            return
        }
        let secret = try credentials.read(.deviceSecret)
        release.signal()
        await adding.value
        #expect(store.state == .paired(paired))
        let stored = try #require(try credentials.read(.pairing))
        #expect(try JSONDecoder().decode(PairingRecord.self, from: stored) == paired)
        #expect(!paired.isRecoveryDevice)
        #expect(try credentials.read(.deviceSecret) == secret)
    }

    @Test func eachEnrollmentFailureSaysWhatToDo() {
        let cases: [(EnrollmentError, Bool, Bool)] = [
            (.codeRefused, true, false), (.tooManyDevices, true, false), (.storage, false, false),
            (.rateLimited, false, false), (.answerNotStored, false, true), (.unreachable, false, true),
        ]
        for (error, startOver, mayBeEnrolled) in cases {
            let outcome = PairingTexts.enrollment(error)
            #expect(outcome.startOver == startOver, "\(error)")
            #expect(outcome.mayBeEnrolled == mayBeEnrolled, "\(error)")
            #expect(!outcome.text.isEmpty)
        }
    }

    @Test func aRefusedCodeAfterALostAnswerStillNamesTheUnknownPhone_AndThenForgetsIt() async {
        server.answers.withLock { $0["/sync/v1/devices"] = 500 }
        store.scanned(PairingFixtures.offerJSON(server: base.absoluteString))
        await store.confirmPairing()
        server.answers.withLock { $0["/sync/v1/devices"] = 403 }
        await store.confirmPairing()
        #expect(store.state == .enterServer)
        #expect(store.notice?.hasSuffix(PairingTexts.unknownPhone) == true)
        // The warning was given once; leaving the next code unused says nothing more.
        store.scanned(PairingFixtures.offerJSON(server: base.absoluteString))
        await store.cancel()
        #expect(store.state == .enterServer)
        #expect(store.notice == nil)
    }
}
