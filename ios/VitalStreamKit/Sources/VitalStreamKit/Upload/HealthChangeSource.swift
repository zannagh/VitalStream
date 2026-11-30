import Foundation

/// The health store as the sync sees it.
public protocol HealthChangeSource: Sendable {
    /// The type identifiers this iPhone can read, each listed in the VS1 type-group map.
    var types: [String] { get }

    /// At most `limit` additions (and the deletions) since `anchor`; all of history when there is none. Throws
    /// `SyncStop.healthLocked` while the iPhone is locked.
    func changes(of type: String, after anchor: Data?, limit: Int) async throws -> HealthChanges
}
