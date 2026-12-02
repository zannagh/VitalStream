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
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .custom { decoder in
            let text = try decoder.singleValueContainer().decode(String.self)
            let plain = Date.ISO8601FormatStyle()
            let fractions = Date.ISO8601FormatStyle(includingFractionalSeconds: true)
            if let date = (try? fractions.parse(text)) ?? (try? plain.parse(text)) {
                return date
            }
            throw DecodingError.dataCorrupted(.init(codingPath: [], debugDescription: "Not a date"))
        }
        return try decoder.decode(NoticeFeed.self, from: data)
    }
}
