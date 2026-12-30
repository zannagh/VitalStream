import Foundation
@testable import VitalStreamKit

/// A credential store in memory for tests: it records the slots saved, in order, and can be made to fail every call as a
/// locked Keychain does.
final class InMemoryCredentialStore: CredentialStore {
    private struct State {
        var values: [CredentialSlot: Data] = [:]
        var saved: [CredentialSlot] = []
        var failing = false
        var failingSaves = false
        var refusedDelete: CredentialSlot?
        var failingAfterSave: CredentialSlot?
    }

    private let state = Locked(State())
    let onWipe = Locked<@Sendable () -> Void>({})
    /// Called before every save and delete.
    let onChange = Locked<@Sendable () -> Void>({})

    var slots: Set<CredentialSlot> { state.withLock { Set($0.values.keys) } }
    var values: [CredentialSlot: Data] { state.withLock { $0.values } }
    var saves: [CredentialSlot] { state.withLock { $0.saved } }

    /// Puts back what was stored at another moment.
    func replace(_ values: [CredentialSlot: Data]) {
        state.withLock { $0.values = values }
    }

    func fail(_ value: Bool) {
        state.withLock { $0.failing = value }
    }

    /// Only saves fail: what is stored can still be read.
    func failSaves(_ value: Bool) {
        state.withLock { $0.failingSaves = value }
    }

    func refuseDelete(of slot: CredentialSlot?) {
        state.withLock { $0.refusedDelete = slot }
    }

    /// The next save of `slot` is kept and then reported as failed, once.
    func failAfterSaving(_ slot: CredentialSlot) {
        state.withLock { $0.failingAfterSave = slot }
    }

    func didWipe() {
        onWipe.withLock { $0 }()
    }

    func read(_ slot: CredentialSlot) throws -> Data? {
        try state.withLock { state in
            try Self.refuseIfFailing(state)
            return state.values[slot]
        }
    }

    func save(_ value: Data, in slot: CredentialSlot) throws {
        onChange.withLock { $0 }()
        try state.withLock { state in
            try Self.refuseIfFailing(state)
            if state.failingSaves {
                throw CredentialStoreError(status: -25308)
            }
            state.values[slot] = value
            state.saved.append(slot)
            if state.failingAfterSave == slot {
                state.failingAfterSave = nil
                throw CredentialStoreError(status: -25308)
            }
        }
    }

    func delete(_ slot: CredentialSlot) throws {
        onChange.withLock { $0 }()
        try state.withLock { state in
            try Self.refuseIfFailing(state)
            if state.refusedDelete == slot {
                throw CredentialStoreError(status: -25308)
            }
            state.values[slot] = nil
        }
    }

    // errSecInteractionNotAllowed: what the Keychain answers before the first unlock.
    private static func refuseIfFailing(_ state: State) throws {
        if state.failing {
            throw CredentialStoreError(status: -25308)
        }
    }
}
