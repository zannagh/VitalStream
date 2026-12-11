import Foundation

/// The answer of `GET /sync/v1/phone-move/samples`: every listed group and epoch that holds stored data, and the newest
/// stored record of each.
public struct PhoneMoveTestAnswer: Decodable, Sendable {
    public let epochs: [PhoneMoveTestEpoch]
    public let records: [PhoneMoveTestRecord]
}
