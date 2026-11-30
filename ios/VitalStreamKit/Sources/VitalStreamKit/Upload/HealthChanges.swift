import Foundation

/// One page of an anchored query for one type: what was added and deleted since the anchor, and the next anchor.
public struct HealthChanges: Equatable, Sendable {
    public let added: [HealthSample]
    public let deleted: [UUID]
    /// Opaque; saved only after the server acknowledged this page.
    public let anchor: Data?

    public init(added: [HealthSample], deleted: [UUID], anchor: Data?) {
        self.added = added
        self.deleted = deleted
        self.anchor = anchor
    }

    public var isEmpty: Bool {
        added.isEmpty && deleted.isEmpty
    }
}
