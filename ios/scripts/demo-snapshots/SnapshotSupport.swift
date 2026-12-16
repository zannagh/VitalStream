import Foundation
import SwiftUI
import VitalStreamKit

// In-memory stand-ins for the snapshot app. Nothing here reaches the Keychain, Health, the network or the disk.

/// A credential store that lives in this process only.
final class MemoryCredentials: CredentialStore, @unchecked Sendable {
    private let lock = NSLock()
    private var values: [CredentialSlot: Data] = [:]

    func read(_ slot: CredentialSlot) throws -> Data? {
        lock.withLock { values[slot] }
    }

    func save(_ value: Data, in slot: CredentialSlot) throws {
        lock.withLock { values[slot] = value }
    }

    func delete(_ slot: CredentialSlot) throws {
        lock.withLock { values[slot] = nil }
    }
}

final class NoOwner: OwnerAuthenticating {
    func authenticate(reason: String) async -> Bool { false }
}

@MainActor
enum SnapshotState {
    /// The first screen's pairing store: nothing stored, so it shows the server entry.
    static func entryStore() -> PairingStore {
        let store = makeStore()
        store.load()
        return store
    }

    /// A store with the demo open, as "Try with sample data" makes it.
    static func demoSession() -> DemoSession {
        let store = makeStore()
        store.load()
        store.enterDemo()
        return store.demo!
    }

    /// The server choice on its own defaults, so nothing of the app's is read. `own` is a self-chosen server, as the
    /// app keeps it after a VitalStream server answered there.
    static func choice(own: String?) -> ServerChoice {
        let defaults = UserDefaults(suiteName: "snapshot-\(UUID().uuidString)")!
        if let own {
            defaults.set(own, forKey: "chosenServer")
        }
        return ServerChoice(defaults: defaults)
    }

    /// Health as the demo's settings show it, with made-up answers and no Health store.
    static let health = DemoHealth(
        groups: {
            [
                HealthGroupSummary(group: "activity", types: 24, asked: 24),
                HealthGroupSummary(group: "body", types: 12, asked: 12),
                HealthGroupSummary(group: "heart", types: 9, asked: 9),
                HealthGroupSummary(group: "sleep", types: 3, asked: 3),
                HealthGroupSummary(group: "vitals", types: 7, asked: 4, notAsked: 3),
            ]
        },
        ask: {})

    private static func makeStore() -> PairingStore {
        PairingStore(
            credentials: MemoryCredentials(), owner: NoOwner(),
            device: DeviceDescription(model: "iPhone", osVersion: "27"))
    }
}
