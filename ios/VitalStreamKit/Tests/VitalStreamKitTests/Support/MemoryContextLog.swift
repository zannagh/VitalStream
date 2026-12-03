import Foundation
@testable import VitalStreamKit

/// A context log in memory.
final class MemoryContextLog: ContextEventLog {
    private let state = Locked<(next: Int64, events: [ContextEvent])>((1, []))

    func record(_ event: ContextEvent) {
        state.withLock { state in
            var numbered = event
            numbered.sequence = state.next
            state.next += 1
            state.events.append(numbered)
        }
    }

    func events(of type: String, after anchor: Int64, limit: Int) -> [ContextEvent] {
        state.withLock { Array($0.events.filter { $0.type == type && $0.sequence > anchor }.prefix(limit)) }
    }

    func drop(type: String, upTo sequence: Int64) {
        state.withLock { $0.events.removeAll { $0.type == type && $0.sequence <= sequence } }
    }

    func wipe() {
        state.withLock { $0.events = [] }
    }
}
