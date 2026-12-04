import Foundation

extension LocationRulesEngine {
    /// Why tracking is held back now, if it is.
    func fallback(at now: Date) -> LocationFallback? {
        let power = state.power
        if power.isLowPowerMode {
            return .lowPowerMode
        }
        if power.thermal >= .serious {
            return .thermal
        }
        if state.lowBattery {
            return .lowBattery
        }
        if let rule = state.settings.activeRule, remainingCap(of: rule, at: now) <= 0 {
            return .dailyCap
        }
        return nil
    }

    func remainingCap(of rule: ActivityRule, at now: Date) -> TimeInterval {
        let used = state.usage.seconds(on: LocalDay(now, calendar: calendar))
        return TimeInterval(rule.dailyCapMinutes * 60) - used
    }

    func stopTime(of session: ActiveSession, rule: ActivityRule, at now: Date) -> Date {
        let noMotion = session.lastMotion.addingTimeInterval(TimeInterval(rule.stopAfterMinutes * 60))
        let longest = session.start.addingTimeInterval(ActiveSession.maxDuration)
        let cap = now.addingTimeInterval(remainingCap(of: rule, at: now))
        return min(noMotion, longest, cap)
    }

    func shouldStop(_ session: ActiveSession, at now: Date) -> Bool {
        guard let rule = state.settings.activeRule, fallback(at: now) == nil else {
            return true
        }
        return now >= stopTime(of: session, rule: rule, at: now)
    }

    mutating func countUsage(until now: Date) {
        guard let session = state.session else {
            return
        }
        state.usage.add(from: session.countedUntil, to: now, calendar: calendar)
        state.session?.countedUntil = max(session.countedUntil, now)
    }

    mutating func stop(at now: Date) {
        state.session = nil
        state.lastStop = now
    }

    mutating func startIfActive(at now: Date) {
        guard let rule = state.settings.activeRule, fallback(at: now) == nil else {
            return
        }
        let needed = state.lastStop == nil ? Self.startActivity : Self.restartActivity
        let active = state.motion.activeDuration(of: rule.kinds, at: now, since: state.lastStop)
        if active >= needed {
            state.session = ActiveSession(start: now)
        }
    }

    func decision(at now: Date, wantsRegion: Bool) -> LocationRulesDecision {
        let held = fallback(at: now)
        let midnight = LocalDay.nextStart(after: now, calendar: calendar)
        let region = state.lastFix.map(DepartureRegion.init(around:))
        guard let session = state.session, let rule = state.settings.activeRule else {
            let tracking = state.settings.activeRule != nil && held == nil
            return LocationRulesDecision(
                mode: .batterySaver, fallback: held, stopAt: nil, nextCheck: held == .dailyCap ? midnight : nil,
                region: wantsRegion && tracking ? region : nil)
        }
        let stopAt = stopTime(of: session, rule: rule, at: now)
        let plan = rule.plan(relaxedBy: session.spacing.steps)
        return LocationRulesDecision(
            mode: plan.map(LocationRulesMode.session) ?? .resting, fallback: nil, stopAt: stopAt,
            nextCheck: min(stopAt, midnight), region: wantsRegion && plan == nil ? region : nil)
    }
}
