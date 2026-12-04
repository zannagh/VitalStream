import Foundation

/// Decides when the phone records more than the Battery saver sources. A pure state machine: no CoreLocation or
/// CoreMotion calls and no clock of its own; the app feeds it inputs with their time and carries out each decision.
public struct LocationRulesEngine: Sendable {
    /// Activity needed to start a session, and to start again after a stop.
    public static let startActivity: TimeInterval = 60
    public static let restartActivity: TimeInterval = 180
    /// Below this speed (m/s) the phone counts as not moving; it stops a session only after the rule's stop time.
    public static let slowSpeed = 0.5

    public internal(set) var state: LocationRulesState
    /// The phone's calendar and time zone. The app sets a new one when the time zone changes.
    public var calendar: Calendar

    public init(state: LocationRulesState = LocationRulesState(), calendar: Calendar) {
        self.state = state
        self.calendar = calendar
    }

    public mutating func handle(_ input: LocationRulesInput, at now: Date) -> LocationRulesDecision {
        clampToClock(now)
        absorbMotion(input, at: now)
        var wantsRegion = settle(at: now)
        let stopRequested = apply(input, at: now, wantsRegion: &wantsRegion)
        if state.session != nil {
            if stopRequested || shouldStop(at: now) {
                stop(at: now)
                wantsRegion = true
            }
        } else {
            startIfActive(at: now)
        }
        return decision(at: now, wantsRegion: wantsRegion)
    }

    /// Motion samples describe the past, so they are taken in before the time since the last input is settled.
    private mutating func absorbMotion(_ input: LocationRulesInput, at now: Date) {
        switch input {
        case let .wake(_, _, history):
            state.motion.merge(history, at: now)
        case let .motion(sample):
            state.motion.merge([sample], at: now)
        default:
            break
        }
    }

    /// Takes in the input; true when it asks a running session to stop.
    private mutating func apply(_ input: LocationRulesInput, at now: Date, wantsRegion: inout Bool) -> Bool {
        switch input {
        case let .wake(_, fix, _):
            wantsRegion = true
            if let fix {
                take(fix, at: now, wantsRegion: &wantsRegion)
            }
            return false
        case .stationary:
            return true
        case let .fix(fix):
            take(fix, at: now, wantsRegion: &wantsRegion)
            return false
        case let .power(power):
            state.update(power: power)
            return false
        case let .settings(settings):
            state.settings = settings
            return false
        case .motion, .tick:
            return false
        }
    }

    /// Records a point. Slow speed starts the slow clock; a fix of unknown accuracy is ignored.
    private mutating func take(_ fix: LocationFix, at now: Date, wantsRegion: inout Bool) {
        guard fix.accuracy >= 0 else {
            return
        }
        state.lastFix = fix
        guard var session = state.session, let rule = state.settings.activeRule else {
            return
        }
        if fix.speed >= Self.slowSpeed {
            session.slowSince = nil
        } else if fix.speed >= 0, session.slowSince == nil {
            session.slowSince = now
        }
        let steps = session.spacing.steps
        let requested = rule.plan(relaxedBy: steps)?.accuracy ?? rule.plan(relaxedBy: rule.maxRelaxation - 1)?.accuracy
        let usable = Double((requested ?? .kilometer).rawValue * 2)
        if session.spacing.observe(fix, maxSteps: rule.maxRelaxation, maxAccuracy: usable) {
            wantsRegion = true
        }
        state.session = session
    }
}
