import Foundation

/// The health store as the sync sees it.
public protocol HealthChangeSource: Sendable {
    /// The type identifiers this iPhone can read, each listed in the VS1 type-group map.
    var types: [String] { get }

    /// At most `limit` additions in `window` (and the deletions) since `anchor`; everything in the window when there is
    /// none. Throws `SyncStop.healthLocked` while the iPhone is locked.
    /// `seriesKey` is the secret that keys the ids a heartbeat series or route is uploaded under.
    func changes(
        of type: String, in window: SampleWindow, after anchor: Data?, limit: Int, seriesKey: Data
    ) async throws -> HealthChanges
}
