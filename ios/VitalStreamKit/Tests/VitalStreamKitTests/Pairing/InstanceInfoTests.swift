import Foundation
import Testing
@testable import VitalStreamKit

/// `GET /auth/instance` as the app reads it, and what "Create an account" makes of it.
struct InstanceInfoTests {
    static func answer(signUp: String = "invite", minApp: String = "0.1.0", version: Int = 1) -> String {
        """
        {"v":\(version),"signUp":"\(signUp)","claimable":false,"source":"https://github.com/zannagh/VitalStream",\
        "minApp":"\(minApp)"}
        """
    }

    private func decode(_ text: String) throws -> InstanceInfo {
        try JSONDecoder().decode(InstanceInfo.self, from: Data(text.utf8))
    }

    @Test func readsInviteAndOpen() throws {
        #expect(try decode(Self.answer()).signUp == .invite)
        #expect(try decode(Self.answer(signUp: "open")).signUp == .open)
        #expect(try decode(Self.answer(minApp: "0.2.0")).minApp == "0.2.0")
    }

    @Test(arguments: [
        #"{"signUp":"invite","minApp":"0.1.0"}"#, #"{"v":1,"signUp":"closed","minApp":"0.1.0"}"#,
        #"{"v":1,"signUp":"invite"}"#, "<html></html>",
    ])
    func refusesWhatIsNotAnInstanceAnswer(_ text: String) {
        #expect(throws: (any Error).self) { try decode(text) }
    }

    @Test(arguments: [
        ("0.1.0", "0.1.0", false), ("0.1.0", "0.2.0", true), ("0.10.0", "0.9.0", false), ("1.0", "1.0.1", true),
        ("1.0.1", "1.0", false), ("0.1.0", "0.1", false), ("2", "10", true),
    ])
    func comparesVersionsNumberByNumber(app: String, minimum: String, needsUpdate: Bool) throws {
        #expect(try decode(Self.answer(minApp: minimum)).needsUpdate(appVersion: app) == needsUpdate)
    }

    @Test func fetchesFromTheServer_AndOnlyAVitalStreamAnswerCounts() async throws {
        let (session, base) = StubURLProtocol.session { _ in (200, [:], Data(Self.answer(signUp: "open").utf8)) }
        let server = try #require(ServerAddress(base.absoluteString))
        #expect(await InstanceInfo.fetch(from: server, session: session)?.signUp == .open)
        #expect(StubURLProtocol.recorded(for: base).map { $0.url?.path() } == ["/auth/instance"])
        #expect(StubURLProtocol.recorded(for: base).first?.httpMethod == "GET")

        for (status, body) in [(200, Self.answer(version: 2)), (200, "{}"), (404, ""), (500, Self.answer())] {
            let (other, otherBase) = StubURLProtocol.session { _ in (status, [:], Data(body.utf8)) }
            #expect(await InstanceInfo.fetch(from: try #require(ServerAddress(otherBase.absoluteString)), session: other) == nil)
        }
    }

    @Test(arguments: [
        ("https://health.example.org", "https://health.example.org/security/delete"),
        ("https://health.example.org:8443", "https://health.example.org:8443/security/delete"),
    ])
    func deletionPageUsesThePairedOrigin(address: String, expected: String) throws {
        let server = try #require(ServerAddress(address))
        #expect(SignUpAdvice.deleteAccountPage(on: server).absoluteString == expected)
    }

    @Test func adviceForEachAnswer() throws {
        let server = try #require(ServerAddress("https://health.example:8443"))
        let page = try #require(URL(string: "https://health.example:8443/signin#signup"))
        #expect(SignUpAdvice(try decode(Self.answer()), server: server, appVersion: "0.1.0") == .inviteOnly(signUpPage: page))
        #expect(SignUpAdvice(try decode(Self.answer(signUp: "open")), server: server, appVersion: "0.1.0") == .open(signUpPage: page))
        #expect(
            SignUpAdvice(try decode(Self.answer(signUp: "open", minApp: "0.2.0")), server: server, appVersion: "0.1.0")
                == .updateNeeded(minApp: "0.2.0"))
        #expect(SignUpAdvice(nil, server: server, appVersion: "0.1.0") == .noServer)
        #expect(SignUpAdvice.inviteOnlyText.contains("github.com/zannagh/VitalStream"))
    }
}
