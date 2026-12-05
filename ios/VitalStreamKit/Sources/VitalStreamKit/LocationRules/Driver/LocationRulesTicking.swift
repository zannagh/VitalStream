import Foundation

/// Sends `LocationRulesDriver.tick()` at a time; nil cancels it.
@MainActor
public protocol LocationRulesTicking: AnyObject {
    func schedule(at date: Date?)
}
