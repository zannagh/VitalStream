import Foundation

/// The last wake and what it decided, for the diagnostics row.
public struct LastSessionCheck: Codable, Equatable, Sendable {
    public let time: Date
    public let wake: WakeReason
    public let outcome: SessionCheck
    /// How many motion samples the wake read.
    public let motionSamples: Int
    /// How long the preset's movement had been under way, in seconds, when the outcome is `tooShort`.
    public let activeSeconds: Int?

    public init(time: Date, wake: WakeReason, outcome: SessionCheck, motionSamples: Int, activeSeconds: Int? = nil) {
        self.time = time
        self.wake = wake
        self.outcome = outcome
        self.motionSamples = motionSamples
        self.activeSeconds = activeSeconds
    }
}
