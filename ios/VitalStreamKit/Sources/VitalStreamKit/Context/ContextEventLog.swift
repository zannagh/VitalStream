import Foundation

/// Where events wait for the sync. They stay on this iPhone, in a file that is readable only after the first unlock
/// and not backed up, and are dropped after `retention` or when the owner turns the feature off.
public protocol ContextEventLog: Sendable {
    /// Records an event and gives it its sequence number.
    func record(_ event: ContextEvent)
    /// Records events in their order, written at once (a workout route's points come by the thousand).
    func record(contentsOf events: [ContextEvent])
    /// At most `limit` events with a sequence above `anchor`, oldest first.
    func events(of type: String, after anchor: Int64, limit: Int) -> [ContextEvent]
    /// Forgets the events already acknowledged (sequence up to `sequence`) of one type.
    func drop(type: String, upTo sequence: Int64)
    /// Forgets every event (the feature was turned off, or the pairing was removed). Numbers are never reused.
    func wipe()
}

extension ContextEventLog {
    public func record(contentsOf events: [ContextEvent]) {
        for event in events {
            record(event)
        }
    }

    /// Erases the log unless the account allows context data. Asked again on the thread that records, after an "off"
    /// was stored elsewhere: an event that passed its check just before may have been saved after the first erase.
    public func wipeUnlessAllowed(_ accountAllows: Bool) {
        if !accountAllows {
            wipe()
        }
    }
}
