import Foundation

/// The device's view of the notice feed: newest first, with the due times of a pending reset and deletion, and of a
/// held unpairing of this iPhone (the server names it only to the phone concerned).
public struct NoticeFeed: Equatable, Sendable, Decodable {
    public let resetDueAt: Date?
    public let deletionDueAt: Date?
    public let phoneUnpairDueAt: Date?
    public let notices: [NoticeItem]

    public init(resetDueAt: Date? = nil, deletionDueAt: Date? = nil, phoneUnpairDueAt: Date? = nil, notices: [NoticeItem]) {
        self.resetDueAt = resetDueAt
        self.deletionDueAt = deletionDueAt
        self.phoneUnpairDueAt = phoneUnpairDueAt
        self.notices = notices
    }

    /// The server writes ISO 8601 times, with or without fractions of a second.
    static func decode(_ data: Data) throws -> NoticeFeed {
        let decoder = ServerJSON.decoder()
        return try decoder.decode(NoticeFeed.self, from: data)
    }
}
