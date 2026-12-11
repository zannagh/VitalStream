import Foundation
import Testing
@testable import VitalStreamKit

/// The server picked on the first screen: the default, an address typed with or without scheme and port, and the check
/// that a VitalStream server answers there.
@MainActor
struct ServerChoiceTests {
    private let defaults = UserDefaults(suiteName: "server-choice-\(UUID().uuidString)")!

    private func choice(answering status: Int = 200, body: String = InstanceInfoTests.answer()) -> (ServerChoice, URL) {
        let (session, base) = StubURLProtocol.session { _ in (status, [:], Data(body.utf8)) }
        return (ServerChoice(defaults: defaults, session: session), base)
    }

    @Test(arguments: [
        ("health.example", "https://health.example"),
        ("health.example:8443", "https://health.example:8443"),
        ("https://health.example:8443", "https://health.example:8443"),
        ("HTTPS://Health.Example:443/", "https://health.example"),
        (" 100.64.0.1:8443 ", "https://100.64.0.1:8443"),
        ("vitalstream.tail1234.ts.net", "https://vitalstream.tail1234.ts.net"),
    ])
    func acceptsHostHostPortAndHttpsHostPort(typed: String, origin: String) {
        #expect(ServerAddress(typed)?.origin == origin)
    }

    @Test(arguments: [
        "", "health.example/vs", "http://health.example", "http://health.example:8080", "http://100.64.0.1:8080",
        "health.example:port", "user@health.example", "https://health.example?x=1", "héalth.example",
    ])
    func refusesOtherAddresses(typed: String) {
        #expect(ServerAddress(typed) == nil)
    }

    @Test func theDefaultServerIsPreselected_AndABuildCanNameAnother() throws {
        let (choice, _) = choice()
        #expect(choice.server.origin == "https://vitalstream.zannagh.me")
        #expect(choice.isDefault)
        let configured = ServerChoice(configured: "health.example", defaults: defaults)
        #expect(configured.server.origin == "https://health.example")
        for unusable in ["", "?", "http://health.example"] {
            #expect(ServerChoice(configured: unusable, defaults: defaults).defaultServer.origin == "https://vitalstream.zannagh.me")
        }
    }

    @Test func anOwnServerIsKeptOnceItAnswers_AndAcrossLaunches() async throws {
        let (choice, base) = choice()
        #expect(await choice.use(base.absoluteString) == nil)
        #expect(choice.server == ServerAddress(base.absoluteString))
        #expect(!choice.isDefault)
        #expect(StubURLProtocol.recorded(for: base).map { $0.url?.path() } == ["/auth/instance"])
        #expect(ServerChoice(defaults: defaults).server == ServerAddress(base.absoluteString))
        choice.useDefault()
        #expect(choice.isDefault)
        #expect(ServerChoice(defaults: defaults).isDefault)
    }

    @Test(arguments: [(200, "<html>Welcome</html>"), (404, ""), (200, InstanceInfoTests.answer(version: 2))])
    func noVitalStreamServerThereIsSaid_AndTheChoiceStays(status: Int, body: String) async {
        let (choice, base) = choice(answering: status, body: body)
        #expect(await choice.use(base.absoluteString) == ServerChoice.noServer)
        #expect(choice.isDefault)
    }

    @Test func aMalformedAddressSendsNothing() async {
        let (choice, base) = choice()
        #expect(await choice.use("health.example/vs") == PairingTexts.addressFormat)
        #expect(StubURLProtocol.recorded(for: base).isEmpty)
    }

    @Test func createAccountAsksTheChosenServer() async throws {
        let (choice, base) = choice(body: InstanceInfoTests.answer(signUp: "open"))
        _ = await choice.use(base.absoluteString)
        let page = try #require(URL(string: base.absoluteString + "/signin#signup"))
        #expect(await choice.signUpAdvice(appVersion: "0.1.0") == .open(signUpPage: page))
        #expect(await choice.signUpAdvice(appVersion: "0.0.9") == .updateNeeded(minApp: "0.1.0"))
    }
}
