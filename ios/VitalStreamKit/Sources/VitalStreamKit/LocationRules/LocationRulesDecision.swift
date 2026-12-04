import Foundation

/// The engine's answer to one input.
public struct LocationRulesDecision: Equatable, Sendable {
    public let mode: LocationRulesMode
    /// Why the preset's tracking is held back; nil when nothing holds it back.
    public let fallback: LocationFallback?
    /// When the session stops unless motion is seen before then.
    public let stopAt: Date?
    /// When to send `.tick`: the stop time, or local midnight during a session or after the daily cap.
    public let nextCheck: Date?
    /// The departure region to set now, replacing the previous one; nil leaves it as it is.
    public let region: DepartureRegion?

    public init(mode: LocationRulesMode, fallback: LocationFallback?, stopAt: Date?, nextCheck: Date?, region: DepartureRegion?) {
        self.mode = mode
        self.fallback = fallback
        self.stopAt = stopAt
        self.nextCheck = nextCheck
        self.region = region
    }
}
