import Foundation
@testable import VitalStreamKit

/// The Keychain's test double. It can be told to fail, and records the order of saves.
final class InMemoryCredentialStore: CredentialStore {
    private let items = Locked<[CredentialSlot: Data]>([:])
    private let failing = Locked(false)
    private let log = Locked<[CredentialSlot]>([])

    let onWipe = Locked<@Sendable () -> Void>({})

    func didWipe() {
        onWipe.withLock { $0 }()
    }

    var slots: Set<CredentialSlot> {
        items.withLock { Set($0.keys) }
    }

    var saves: [CredentialSlot] {
        log.withLock { $0 }
    }

    func fail(_ value: Bool) {
        failing.withLock { $0 = value }
    }

    func read(_ slot: CredentialSlot) throws -> Data? {
        try check()
        return items.withLock { $0[slot] }
    }

    func save(_ value: Data, in slot: CredentialSlot) throws {
        try check()
        items.withLock { $0[slot] = value }
        log.withLock { $0.append(slot) }
    }

    func delete(_ slot: CredentialSlot) throws {
        try check()
        _ = items.withLock { $0.removeValue(forKey: slot) }
    }

    private func check() throws {
        if failing.withLock({ $0 }) {
            throw CredentialStoreError(status: -25308)
        }
    }
}
