import Foundation

/// The health store as the sync sees it.
public protocol HealthChangeSource: Sendable {
    /// The type identifiers this iPhone can read, each listed in the VS1 type-group map.
    var types: [String] { get }

    /// At most `limit` additions in `window` (and the deletions) since `anchor`; everything in the window when there is
    /// none. Throws `SyncStop.healthLocked` while the iPhone is locked.
    func changes(of type: String, in window: SampleWindow, after anchor: Data?, limit: Int) async throws -> HealthChanges

    /// Reads a series that an earlier page left out because Health had not yet given all its points (see
    /// `HealthChanges.deferred`).
    func retrySeries(of type: String, uuid: UUID) async throws -> SeriesRetry

    /// Whether samples of `type` already read may still be sent. False for context data the owner turned off while a
    /// sync was running: those samples are dropped, not sent.
    func mayUpload(type: String) -> Bool
}

extension HealthChangeSource {
    public func mayUpload(type: String) -> Bool {
        true
    }
}

/// What a second try at a deferred series came to.
public enum SeriesRetry: Equatable, Sendable {
    /// All its points were read: the samples to upload.
    case records([HealthSample])
    /// Health still gives fewer points than the series holds.
    case incomplete
    /// The series is no longer in Health (or its type is off): nothing to wait for.
    case gone
}
