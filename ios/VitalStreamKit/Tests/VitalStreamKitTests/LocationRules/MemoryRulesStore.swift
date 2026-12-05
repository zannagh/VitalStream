import Foundation
@testable import VitalStreamKit

/// The engine's state in memory.
final class MemoryRulesStore: LocationRulesStateStore {
    var stored: LocationRulesState?
    var saves = 0

    func load() -> LocationRulesState? {
        stored
    }

    func save(_ state: LocationRulesState) {
        stored = state
        saves += 1
    }

    func erase() {
        stored = nil
    }
}
