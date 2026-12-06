import Foundation

/// The device's view of the notice feed: newest first, with the due times of a pending reset and deletion.
public struct NoticeFeed: Equatable, Sendable, Decodable {
    public let resetDueAt: Date?
    public let deletionDueAt: Date?
    public let notices: [NoticeItem]

    public init(resetDueAt: Date? = nil, deletionDueAt: Date? = nil, notices: [NoticeItem]) {
        self.resetDueAt = resetDueAt
        self.deletionDueAt = deletionDueAt
        self.notices = notices
    }

    /// The server writes ISO 8601 times, with or without fractions of a second.
    static func decode(_ data: Data) throws -> NoticeFeed {
        let decoder = ServerJSON.decoder()
        return try decoder.decode(NoticeFeed.self, from: data)
    }
}
