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

    func remainingCap(of rule: ActivityRule, at date: Date) -> TimeInterval {
        let used = state.usage.seconds(on: LocalDay(date, calendar: calendar))
        return TimeInterval(rule.dailyCapMinutes * 60) - used
    }

    /// While resting only the Battery saver sources run, so the time does not count towards the cap.
    func isResting(_ session: ActiveSession, rule: ActivityRule) -> Bool {
        rule.plan(relaxedBy: session.spacing.steps) == nil
    }

    /// When the session ends if nothing new arrives: no motion, slow for the rule's stop time, 3 h, or the cap.
    func stopTime(of session: ActiveSession, rule: ActivityRule) -> Date {
        let stopAfter = TimeInterval(rule.stopAfterMinutes * 60)
        var times = [session.lastMotion.addingTimeInterval(stopAfter), session.start.addingTimeInterval(ActiveSession.maxDuration)]
        if let slowSince = session.slowSince {
            times.append(slowSince.addingTimeInterval(stopAfter))
        }
        if !isResting(session, rule: rule) {
            let counted = session.countedUntil
            let cap = counted.addingTimeInterval(remainingCap(of: rule, at: counted))
            let midnight = LocalDay.nextStart(after: counted, calendar: calendar)
            times.append(cap < midnight ? cap : midnight.addingTimeInterval(TimeInterval(rule.dailyCapMinutes * 60)))
        }
        return times.min() ?? session.start
    }

    func shouldStop(at now: Date) -> Bool {
        guard let session = state.session, let rule = state.settings.activeRule, fallback(at: now) == nil else {
            return true
        }
        return now >= stopTime(of: session, rule: rule)
    }

    /// Counts the time since the last input, and ends the session at its stop time if that has passed; true when it
    /// ended. A late input (a relaunch, a suspended app) does not count the time after the stop.
    mutating func settle(at now: Date) -> Bool {
        guard var session = state.session, let rule = state.settings.activeRule else {
            return false
        }
        if let moved = state.motion.lastMotion(of: rule.kinds, at: now) {
            session.lastMotion = max(session.lastMotion, min(moved, now))
        }
        state.session = session
        let stopAt = stopTime(of: session, rule: rule)
        let end = min(now, stopAt)
        if !isResting(session, rule: rule) {
            state.usage.add(from: session.countedUntil, to: end, calendar: calendar)
        }
        state.session?.countedUntil = max(session.countedUntil, end)
        guard now >= stopAt else {
            return false
        }
        stop(at: end)
        return true
    }

    /// After the clock went back, no remembered moment may lie in the future.
    mutating func clampToClock(_ now: Date) {
        if let lastStop = state.lastStop, lastStop > now {
            state.lastStop = now
        }
        state.session?.clamp(to: now)
        state.motion.clamp(to: now)
    }

    mutating func stop(at time: Date) {
        state.session = nil
        state.lastStop = time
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
        let stopAt = stopTime(of: session, rule: rule)
        let plan = rule.plan(relaxedBy: session.spacing.steps)
        return LocationRulesDecision(
            mode: plan.map(LocationRulesMode.session) ?? .resting, fallback: nil, stopAt: stopAt,
            nextCheck: min(stopAt, midnight), region: wantsRegion && plan == nil ? region : nil)
    }
}
