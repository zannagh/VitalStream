import Foundation

/// What a wake decided about an activity session, for the diagnostics row: why one started or why none did. Stays on
/// this iPhone and is never uploaded.
public enum SessionCheck: String, Codable, Sendable, CaseIterable {
    /// A session started, and live updates with it.
    case started
    /// A session was already running.
    case running
    /// A session started, but iOS refused location updates in the background (Always or the background mode missing).
    case liveUpdatesRefused
    /// The motion history came back empty: Motion & Fitness off, or iOS gave nothing for the time asked.
    case noMotionData
    /// The latest motion is no walk, run or ride of the preset at medium confidence or better.
    case notMoving
    /// Moving, but not long enough yet (a minute for the first session, three after a stop).
    case tooShort
    case lowPowerMode
    case thermal
    case lowBattery
    case dailyCap

    init(_ fallback: LocationFallback) {
        self = switch fallback {
        case .lowPowerMode: .lowPowerMode
        case .thermal: .thermal
        case .lowBattery: .lowBattery
        case .dailyCap: .dailyCap
        }
    }
}
