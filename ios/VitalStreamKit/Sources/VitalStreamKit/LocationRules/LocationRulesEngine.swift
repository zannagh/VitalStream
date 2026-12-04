import Foundation

/// Decides when the phone records more than the Battery saver sources. A pure state machine: no CoreLocation or
/// CoreMotion calls and no clock of its own; the app feeds it inputs with their time and carries out each decision.
public struct LocationRulesEngine: Sendable {
    /// Activity needed to start a session, and to start again after a stop.
    public static let startActivity: TimeInterval = 60
    public static let restartActivity: TimeInterval = 180
    /// Below this speed (m/s) a session stops.
    public static let stopSpeed = 0.5

    public internal(set) var state: LocationRulesState
    public let calendar: Calendar

    public init(state: LocationRulesState = LocationRulesState(), calendar: Calendar) {
        self.state = state
        self.calendar = calendar
    }

    public mutating func handle(_ input: LocationRulesInput, at now: Date) -> LocationRulesDecision {
        countUsage(until: now)
        var wantsRegion = false
        let stopRequested = apply(input, at: now, wantsRegion: &wantsRegion)
        if let session = state.session {
            if stopRequested || shouldStop(session, at: now) {
                stop(at: now)
                wantsRegion = true
            }
        } else {
            startIfActive(at: now)
        }
        return decision(at: now, wantsRegion: wantsRegion)
    }

    /// Takes in the input; true when it asks a running session to stop.
    private mutating func apply(_ input: LocationRulesInput, at now: Date, wantsRegion: inout Bool) -> Bool {
        switch input {
        case let .wake(_, fix, history):
            state.motion.merge(history, at: now)
            wantsRegion = true
            return fix.map { take($0, wantsRegion: &wantsRegion) } ?? false
        case let .motion(sample):
            state.motion.merge([sample], at: now)
            if let kinds = state.settings.activeRule?.kinds, sample.counts(for: kinds) {
                state.session?.lastMotion = now
            }
            return false
        case .stationary:
            return true
        case let .fix(fix):
            return take(fix, wantsRegion: &wantsRegion)
        case let .power(power):
            state.update(power: power)
            return false
        case let .settings(settings):
            state.settings = settings
            return false
        case .tick:
            return false
        }
    }

    /// Records a point; true when its speed asks the session to stop.
    private mutating func take(_ fix: LocationFix, wantsRegion: inout Bool) -> Bool {
        state.lastFix = fix
        guard state.session != nil, let rule = state.settings.activeRule else {
            return false
        }
        if fix.speed >= 0, fix.speed < Self.stopSpeed {
            return true
        }
        if state.session?.spacing.observe(fix, maxSteps: rule.maxRelaxation) == true {
            wantsRegion = true
        }
        return false
    }
}
