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
