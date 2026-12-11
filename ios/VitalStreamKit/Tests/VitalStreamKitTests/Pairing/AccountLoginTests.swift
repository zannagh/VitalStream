import Foundation
import Testing
@testable import VitalStreamKit

@MainActor
struct AccountLoginTests {
    private func login(_ server: FakeAccountServer) throws -> (AccountLogin, URL) {
        let (session, base) = StubURLProtocol.session { server.answer($0) }
        return (AccountLogin(server: try #require(ServerAddress(base.absoluteString)), session: session), base)
    }

    @Test func appleSignInThenTheRecoveryDeviceUsesTheSessionAndTheOrigin() async throws {
        let server = FakeAccountServer()
        let (login, base) = try login(server)
        let apple = StubAuthorizers()
        try await login.signInWithApple(apple)
        _ = try await login.addRecoveryDevice(as: DeviceDescription(model: "iPhone18,1", osVersion: "27.0"))
        #expect(apple.appleNonces == ["server-nonce"])
        let requests = StubURLProtocol.recorded(for: base)
        #expect(requests.map { $0.url?.path() } == ["/auth/apple/app/nonce", "/auth/apple/app", "/account/recovery-device"])
        #expect(requests.allSatisfy { $0.value(forHTTPHeaderField: "Origin") == base.absoluteString })
        #expect(requests[2].value(forHTTPHeaderField: "Cookie") == "__Host-vs_session=abc")
        await login.end()
        #expect(StubURLProtocol.recorded(for: base).last?.url?.path() == "/auth/logout")
    }

    @Test func anUnlinkedAppleIDSignsInNowhere() async throws {
        let server = FakeAccountServer()
        server.answers.withLock { $0["/auth/apple/app"] = 403 }
        let (login, _) = try login(server)
        await #expect(throws: LoginError.appleNotLinked) { try await login.signInWithApple(StubAuthorizers()) }
    }

    @Test func passkeySignInIsOnlyForTheServersOwnName() async throws {
        let server = FakeAccountServer()
        let (login, base) = try login(server)
        let passkeys = StubAuthorizers()
        try await login.signInWithPasskey(passkeys)
        #expect(passkeys.relyingParties == [base.host()!])
        let finish = try #require(StubURLProtocol.recorded(for: base).last)
        #expect(finish.value(forHTTPHeaderField: "Cookie") == "__Host-vs_ceremony=xyz")
        #expect(finish.sentJSON["ceremony"] as? String == "handle")

        server.relyingParty.withLock { $0 = "bank.test" }
        await #expect(throws: LoginError.serverMismatch) { try await login.signInWithPasskey(passkeys) }
        #expect(passkeys.relyingParties.count == 1)
    }
}
