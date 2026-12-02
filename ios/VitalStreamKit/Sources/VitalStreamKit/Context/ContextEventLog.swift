import Foundation

/// Where events wait for the sync. They stay on this iPhone, in a file that is readable only after the first unlock
/// and not backed up, and are dropped after `retention` or when the owner turns the feature off.
public protocol ContextEventLog: Sendable {
    /// Records an event and gives it its sequence number.
    func record(_ event: ContextEvent)
    /// At most `limit` events with a sequence above `anchor`, oldest first.
    func events(of type: String, after anchor: Int64, limit: Int) -> [ContextEvent]
    /// Forgets the events already acknowledged (sequence up to `sequence`) of one type.
    func drop(type: String, upTo sequence: Int64)
    /// Forgets every event (the feature was turned off, or the pairing was removed). Numbers are never reused.
    func wipe()
}
