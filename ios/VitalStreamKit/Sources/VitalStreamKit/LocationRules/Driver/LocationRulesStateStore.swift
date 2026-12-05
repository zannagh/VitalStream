import Foundation

/// Keeps the engine's state across launches.
public protocol LocationRulesStateStore: AnyObject {
    func load() -> LocationRulesState?
    func save(_ state: LocationRulesState)
    func erase()
}
