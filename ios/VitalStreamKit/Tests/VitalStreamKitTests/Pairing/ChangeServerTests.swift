import Foundation
import Testing
@testable import VitalStreamKit

/// Changing the server keeps the old account's phone keys: its slot is archived, never deleted.
@MainActor
struct ChangeServerTests {
    @Test func changingTheServerArchivesTheOldAccountsSlot_AndDeletesThePairing() async throws {
        let server = FakeAccountServer()
        let (session, base) = StubURLProtocol.session { server.answer($0) }
        let user = UUID()
        let credentials = try PairingFixtures.paired(base, secret: .random(), accountId: user)
        let stubs = StubAuthorizers()
        let store = PairingStore(
            credentials: credentials, apple: stubs, passkeys: stubs, owner: stubs,
            device: DeviceDescription(model: "iPhone18,1", osVersion: "27.0"), session: session, now: { PairingFixtures.now })
        store.load()
        let folder = SlotFolder()
        defer { folder.remove() }
        let slots = try folder.store()
        try SlotFolder.startNewAccount(slots, user)

        await store.changeServer { store.archiveSlot(of: $0, in: slots) }

        #expect(store.state == .enterServer)
        #expect(StubURLProtocol.recorded(for: base).last?.httpMethod == "DELETE")
        #expect(credentials.slots.isEmpty)
        let files = try FileManager.default.contentsOfDirectory(atPath: folder.url.path)
        let name = user.uuidString.lowercased() + ".slot"
        #expect(!files.contains(name))
        #expect(files.contains { $0.hasPrefix(name + ".") && $0.hasSuffix(".archived") })
    }

    @Test func withoutTheOwnerNothingIsArchived() async throws {
        let (session, base) = StubURLProtocol.session { FakeAccountServer().answer($0) }
        let stubs = StubAuthorizers()
        stubs.ownerAllows = false
        let store = PairingStore(
            credentials: try PairingFixtures.paired(base, secret: .random(), accountId: UUID()), apple: stubs, passkeys: stubs,
            owner: stubs, device: DeviceDescription(model: "m", osVersion: "o"), session: session)
        store.load()
        var archived = false
        await store.changeServer { _ in archived = true }
        #expect(!archived)
        #expect(StubURLProtocol.recorded(for: base).isEmpty)
    }
}
