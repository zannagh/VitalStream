import Foundation

extension LocationRulesEngine {
    /// Why no session runs now, when none does; nil while one runs or no preset asks for one.
    public func whyNoSession(at now: Date) -> (outcome: SessionCheck, activeSeconds: Int?)? {
        guard state.session == nil, let rule = state.settings.activeRule else {
            return nil
        }
        if let held = fallback(at: now) {
            return (SessionCheck(held), nil)
        }
        guard let latest = state.motion.samples.last(where: { $0.start <= now }) else {
            return (.noMotionData, nil)
        }
        guard latest.counts(for: rule.kinds) else {
            return (.notMoving, nil)
        }
        let active = state.motion.activeDuration(of: rule.kinds, at: now, since: state.lastStop)
        return (.tooShort, Int(active))
    }
}
