import Foundation

/// One page of an anchored query for one type: what was added and deleted since the anchor, and the next anchor.
public struct HealthChanges: Equatable, Sendable {
    public let added: [HealthSample]
    public let deleted: [UUID]
    /// Opaque; saved only after the server acknowledged this page.
    public let anchor: Data?
    /// Series (HealthKit's own uuids) left out of `added` because Health gave fewer of their points than they hold. The
    /// anchor moves on past them and the sync reads each again later, so one series that never reads whole holds up
    /// nothing.
    public let deferred: [UUID]

    /// Health answered for none of the page's series in time: the page counts, but the type is not read further now.
    public let timedOut: Bool

    public init(
        added: [HealthSample], deleted: [UUID], anchor: Data?, deferred: [UUID] = [], timedOut: Bool = false
    ) {
        self.added = added
        self.deleted = deleted
        self.anchor = anchor
        self.deferred = deferred
        self.timedOut = timedOut
    }

    /// The end of the window. A page that only names deferred series is not: more may follow it.
    public var isEmpty: Bool {
        added.isEmpty && deleted.isEmpty && deferred.isEmpty && !timedOut
    }
}
