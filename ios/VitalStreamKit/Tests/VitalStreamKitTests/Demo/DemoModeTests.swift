import Foundation
import Testing
@testable import VitalStreamKit

/// The demo next to a real pairing store: it shows its synthetic data, blocks a real pairing while open, makes no
/// request, and leaves no pairing, Keychain item or slot behind.
@MainActor
struct DemoModeTests {
    private struct Setup {
        let keychain = FakeKeychain()
        let slots = SlotFolder()
        let store: PairingStore
        let base: URL

        @MainActor
        init() {
            let (session, base) = StubURLProtocol.session { _ in (500, [:], Data()) }
            self.base = base
            store = PairingStore(
                credentials: KeychainCredentialStore(service: "synthetic", onWipe: {}, calls: keychain),
                owner: StubAuthorizers(), device: DeviceDescription(model: "iPhone18,1", osVersion: "27.0"),
                session: session, now: { PairingFixtures.now })
            store.load()
        }

        var qr: String { PairingFixtures.offerJSON(server: base.absoluteString) }
    }

    @Test func enteringAndLeavingTheDemoLeavesNothingBehind() throws {
        let setup = Setup()
        defer { setup.slots.remove() }
        #expect(setup.store.state == .enterServer)

        setup.store.enterDemo()
        let demo = try #require(setup.store.demo)
        #expect(demo.wakes.entries.count == 5)
        #expect(demo.types.allSatisfy { $0.healthCount != nil && $0.group != nil })
        setup.store.leaveDemo()

        #expect(setup.store.demo == nil)
        #expect(setup.store.state == .enterServer)
        #expect(setup.keychain.accounts.isEmpty)
        #expect(!FileManager.default.fileExists(atPath: setup.slots.url.path()))
        // A real pairing starts again once the demo is left.
        setup.store.scanned(setup.qr)
        if case .confirmPairing = setup.store.state {} else {
            Issue.record("a code after the demo was not taken: \(setup.store.state)")
        }
    }

    @Test func aRealPairingCannotStartAndNothingIsSentWhileTheDemoIsOpen() async {
        let setup = Setup()
        setup.store.enterDemo()

        setup.store.scanned(setup.qr)
        await setup.store.confirmPairing()
        await setup.store.confirmSetup()
        await setup.store.confirmRecovery()
        _ = try? await DemoNoticeSource().feed()

        #expect(setup.store.state == .enterServer)
        #expect(setup.store.demo != nil)
        #expect(setup.keychain.accounts.isEmpty)
        #expect(StubURLProtocol.recorded(for: setup.base).isEmpty)
    }

    @Test func theDemoOpensOnlyFromTheFirstScreen() {
        let setup = Setup()
        setup.store.scanned(setup.qr)
        setup.store.enterDemo()
        #expect(setup.store.demo == nil)
    }
}
